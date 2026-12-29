package my.iium.untune;

import android.annotation.TargetApi;
import android.app.Activity;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.ServiceInfo;
import android.media.AudioAttributes;
import android.media.AudioDeviceCallback;
import android.media.AudioDeviceInfo;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioPlaybackCaptureConfiguration;
import android.media.AudioRecord;
import android.media.AudioTrack;
import android.media.projection.MediaProjection;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.Process;
import android.util.Log;

/**
 * Live: takes the sound other apps play (AudioPlaybackCapture, Android 10+), removes the music on the phone and
 * plays the voice. The microphone is never opened.
 *
 * The original is silenced by muting the media stream. Android copies an app's sound for capture before the
 * volume is applied, so the copy keeps its full level. The voice is played on the alarm stream, which has its own
 * volume. Both volumes are put back when Live stops, and at the next start if the app was killed.
 *
 * Android's permission to capture belongs to the MediaProjection object and ends with it. So "Stop" only pauses: the
 * projection stays (state "ready", nothing is captured), and the next start needs no question. When the one-time setup
 * gave UnTune the permission for good (Access.unlocked), Stop really ends everything.
 */
@TargetApi(Build.VERSION_CODES.Q)
public class LiveService extends Service {

    static final String TAG = "UnTuneLive", STOP = "my.iium.untune.STOP", PAUSE = "my.iium.untune.PAUSE", RESUME = "my.iium.untune.RESUME", CONSENT = "consent";
    static final String LOUDER = "my.iium.untune.LOUDER", QUIETER = "my.iium.untune.QUIETER";
    private static final int NOTE = 7;

    /** What the page shows. Written by the audio thread, read by the plugin. */
    static final class Stats {
        volatile String state = "off";          // off, ready (paused, Android will not ask), starting, waiting, on, blocked, error
        volatile String error = "", note = "", model = "", route = "";
        volatile float volume, inDb = -100, outDb = -100, msAvg, msMax, delayMs, reserveMs;
        volatile int gaps, dropped, threads;
        volatile long blocks;
        volatile boolean switched, mediaMuted, dnd, asleep;
        volatile Separator bands;               // its last picture, while music is being removed
    }

    static volatile Stats stats = new Stats();
    static volatile LiveService running;

    private AudioManager audio;
    private MediaProjection projection;
    private volatile boolean alive;
    private volatile Separator separator, nextSeparator;
    private volatile String wantedModel = "", loadedModel = "";       // loadedModel: the wish that `separator` answers
    private volatile boolean closing;
    private String model = "";
    private int modelThreads = 1;
    private float autoMs = 100;                                 // the reserve in automatic mode
    private volatile Thread worker;
    private Thread last, loader;
    private volatile AudioTrack track;
    private volatile int device = AudioDeviceInfo.TYPE_BUILTIN_SPEAKER;
    static volatile long watched;                               // when the page last asked: the picture is drawn only then
    private final Object idle = new Object();
    private int shownVolume = -1;
    private final Handler main = new Handler(Looper.getMainLooper());

    @Override
    public IBinder onBind(Intent i) {
        return null;
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int id) {
        if (intent != null && (LOUDER.equals(intent.getAction()) || QUIETER.equals(intent.getAction()))) {
            if (alive) Volumes.set(this, 0, LOUDER.equals(intent.getAction()) ? 1 : -1);
            else stopSelf();
            return START_NOT_STICKY;
        }
        String act = intent == null ? STOP : intent.getAction();
        if (STOP.equals(act)) {
            finish(null);
            return START_NOT_STICKY;
        }
        if (PAUSE.equals(act)) {
            pause(null);
            return START_NOT_STICKY;
        }
        if (projection != null || RESUME.equals(act)) {
            if (!resume()) stopSelf();
            return START_NOT_STICKY;
        }
        audio = (AudioManager) getSystemService(AUDIO_SERVICE);
        stats = new Stats();
        stats.state = "starting";
        Settings.load(this);
        try {
            foreground();
            Intent consent = intent.getParcelableExtra(CONSENT);
            MediaProjectionManager pm = (MediaProjectionManager) getSystemService(MEDIA_PROJECTION_SERVICE);
            projection = pm.getMediaProjection(Activity.RESULT_OK, consent);
            projection.registerCallback(
                new MediaProjection.Callback() {
                    @Override
                    public void onStop() {
                        finish(alive ? "Android ended the audio capture. Press Start to allow it again." : null);
                    }
                },
                main
            );
            running = this;
            resume();
        } catch (Exception e) {
            Log.e(TAG, "start", e);
            finish("Live could not start: " + e.getMessage());
        }
        return START_NOT_STICKY;
    }

    /** Starts removing the music with the permission it already has. */
    boolean resume() {
        if (projection == null) return false;
        if (worker != null) return true;
        stats = new Stats();
        stats.state = "starting";
        shownVolume = -1;
        final Thread before = last;
        worker = new Thread(() -> {
            try {
                if (before != null) before.join();               // Stop and Start in quick succession: one at a time
            } catch (InterruptedException e) {
                return;
            }
            synchronized (idle) {
                if (worker != Thread.currentThread()) return;
                alive = true;
            }
            run();
        }, "untune-live");
        worker.start();
        note(-1);
        LiveTile.refresh(this);
        return true;
    }

    /** Stops removing the music and keeps the permission, so that Android does not ask at the next start. */
    void pause(String why) {
        if (Access.unlocked(this)) {
            if (why != null) stats.note = why;
            finish(null);
            return;
        }
        main.post(() -> {
            if (worker == null) return;
            halt();
            stats.note = why == null ? "" : why;
            stats.state = "ready";
            note(-1);
            LiveTile.refresh(this);
        });
    }

    /** Ends the audio thread and puts the volumes back. */
    private void halt() {
        Thread w;
        synchronized (idle) {
            alive = false;
            w = worker;
            worker = null;
            if (w != null) last = w;
            idle.notifyAll();
        }
        if (w != null && w != Thread.currentThread()) {
            try {
                w.join(1500);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            }
        }
        Volumes.restore(this);
    }

    private void note(int percent) {
        ((NotificationManager) getSystemService(NOTIFICATION_SERVICE)).notify(NOTE, notification(percent));
    }

    private void foreground() {
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        nm.createNotificationChannel(new NotificationChannel("live", "Live music removal", NotificationManager.IMPORTANCE_LOW));
        startForeground(NOTE, notification(-1), ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
    }

    private Notification.Action button(String label, String action, int id) {
        PendingIntent p = PendingIntent.getService(this, id, new Intent(this, LiveService.class).setAction(action), PendingIntent.FLAG_IMMUTABLE);
        return new Notification.Action.Builder(null, label, p).build();
    }

    private Notification notification(int percent) {
        Notification.Builder b = new Notification.Builder(this, "live")
            .setSmallIcon(R.drawable.ic_untune)
            .setColor(0xFF12B878)
            .setContentIntent(PendingIntent.getActivity(this, 2, new Intent(this, MainActivity.class), PendingIntent.FLAG_IMMUTABLE))
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setShowWhen(false);
        if (!alive && projection != null && "ready".equals(stats.state)) {
            return b.setContentTitle("UnTune is ready").setContentText("Nothing is being captured. Android will not ask again.")
                .addAction(button("Start", RESUME, 5)).addAction(button("Turn off", STOP, 1)).build();
        }
        return b.setContentTitle("Removing the music")
            .setContentText(percent < 0 ? "Sound only. The screen is not recorded." : "Volume " + percent + "%. Sound only, the screen is not recorded.")
            .addAction(button("Volume \u2212", QUIETER, 3))
            .addAction(button("Volume +", LOUDER, 4))
            .addAction(button("Stop", PAUSE, 6))
            .build();
    }

    private void volumeChanged(int level, int max) {
        main.post(() -> {
            int percent = Math.round(100f * level / max);
            if (!alive || percent == shownVolume) return;
            shownVolume = percent;
            note(percent);
        });
    }

    /** Stop everything and put the volumes back. Safe to call more than once and from any thread. */
    void finish(String error) {
        main.post(() -> {
            boolean first = worker != null;
            closing = true;
            Thread w = worker;
            halt();
            if (w == null || !w.isAlive()) closeModels();       // otherwise the audio thread closes them when it ends
            if (projection != null) {
                MediaProjection p = projection;
                projection = null;
                try {
                    p.stop();
                } catch (Exception e) {
                    Log.w(TAG, "projection", e);
                }
            }
            if (error != null && (first || "starting".equals(stats.state))) {
                stats.error = error;
                stats.state = "error";
            } else if (!"error".equals(stats.state)) stats.state = "off";
            if (running == this) running = null;
            stopForeground(true);
            stopSelf();
            LiveTile.refresh(this);
        });
    }

    private synchronized void closeModels() {
        try {
            if (nextSeparator != null) nextSeparator.close();
            if (separator != null) separator.close();
        } catch (Exception e) {
            Log.w(TAG, "close", e);
        }
        nextSeparator = separator = null;
        loadedModel = "";
    }

    @Override
    public void onDestroy() {
        alive = false;
        Volumes.restore(this);
        if (running == this) running = null;
        super.onDestroy();
    }

    // ------------------------------------------------------------------ model
    /** V19 if this phone runs it with time to spare, otherwise Light V19. What was found is remembered, so later starts are quick. */
    static Separator choose(Context c, String wanted) throws Exception {
        if ("light".equals(wanted)) return open(c, "light", 1);
        boolean auto = "auto".equals(wanted);
        SharedPreferences p = c.getSharedPreferences("untune-speed", MODE_PRIVATE);
        if (auto && System.currentTimeMillis() < p.getLong("lightUntil", 0)) {
            stats.switched = true;
            return open(c, "light", 1);
        }
        int known = p.getInt("threads", 0);
        if (known > 0) {
            Separator s = open(c, "best", known);
            if (time(s, 30) < 8.5f) return s;
            s.close();
        }
        int cores = Runtime.getRuntime().availableProcessors();
        Separator best = null;
        float bestMs = Float.MAX_VALUE;
        int threads = 1;
        for (int t : cores >= 4 ? new int[] {1, 2, 4} : new int[] {1, 2}) {          // the fewest threads that keep up
            Separator s = open(c, "best", t);
            float ms = time(s, 60);
            Log.i(TAG, "V19 with " + t + " threads: " + ms + " ms per block (slow blocks)");
            if (ms < bestMs) {
                if (best != null) best.close();
                best = s;
                bestMs = ms;
                threads = t;
            } else s.close();
            if (bestMs < 7f) break;
        }
        if (auto && bestMs > 9f) {
            best.close();
            tooSlow(c);
            return open(c, "light", 1);
        }
        p.edit().putInt("threads", threads).apply();
        stats.model = "best";
        stats.threads = threads;
        return best;
    }

    /** Light V19 for the next day; then V19 gets another chance (the phone may only have been busy or hot). */
    private static void tooSlow(Context c) {
        stats.switched = true;
        c.getSharedPreferences("untune-speed", MODE_PRIVATE).edit().remove("threads").putLong("lightUntil", System.currentTimeMillis() + 24 * 3600_000L).apply();
    }

    static Separator open(Context c, String model, int threads) throws Exception {
        Separator s = new Separator(c.getAssets(), "light".equals(model) ? "untune_light_v19_int8" : "untune_v19_core_int8", threads);
        stats.model = model;
        stats.threads = threads;
        return s;
    }

    /** Time of a slow block (1 in 10), in ms. */
    static float time(Separator s, int blocks) throws Exception {
        float[][] x = new float[2][512], y = new float[2][512];
        java.util.Random r = new java.util.Random(1);
        for (float[] c : x) for (int i = 0; i < 512; i++) c[i] = 0.1f * (float) r.nextGaussian();
        float[] t = new float[blocks];
        for (int i = -15; i < t.length; i++) {
            long a = System.nanoTime();
            s.process(x, y);
            if (i >= 0) t[i] = (System.nanoTime() - a) / 1e6f;
        }
        s.reset();
        java.util.Arrays.sort(t);
        return t[blocks * 9 / 10];
    }

    /** The user picked another model while Live is on: load it on its own thread, then swap between two blocks. */
    synchronized void changeModel(String wanted) {
        if (!alive || wanted.equals(wantedModel) || (loader != null && loader.isAlive())) return;
        wantedModel = wanted;
        loader = new Thread(() -> {
            try {
                nextSeparator = choose(this, wanted);
                loadedModel = wanted;
            } catch (Exception e) {
                Log.e(TAG, "model", e);
            }
        }, "untune-model");
        loader.start();
    }

    // ------------------------------------------------------------------ audio loop
    private static float db(double energy, int n) {
        return (float) (10 * Math.log10(energy / n + 1e-10));
    }

    private void run() {
        Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO);
        AudioRecord rec = null;
        AudioDeviceCallback devices = null;
        BroadcastReceiver keys = null;
        AudioManager.AudioPlaybackCallback players = null;
        String failure = null;
        try {
            Settings set = Settings.current;
            wantedModel = set.model;
            Separator kept = nextSeparator != null ? nextSeparator : separator;
            if (kept != null && set.model.equals(loadedModel)) {        // paused before: the model is still in memory
                if (kept != separator && separator != null) separator.close();
                separator = kept;
                nextSeparator = null;
                separator.reset();
                stats.model = model;
                stats.threads = modelThreads;
            } else {
                closeModels();
                separator = choose(this, set.model);
                loadedModel = set.model;
            }
            model = stats.model;
            modelThreads = stats.threads;
            final int rate = separator.rate, hop = separator.hop;

            AudioPlaybackCaptureConfiguration cfg = new AudioPlaybackCaptureConfiguration.Builder(projection)
                .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
                .addMatchingUsage(AudioAttributes.USAGE_GAME)
                .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN)
                .build();
            AudioFormat in = new AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_FLOAT).setSampleRate(rate)
                .setChannelMask(AudioFormat.CHANNEL_IN_STEREO).build();
            int minIn = AudioRecord.getMinBufferSize(rate, AudioFormat.CHANNEL_IN_STEREO, AudioFormat.ENCODING_PCM_FLOAT);
            rec = new AudioRecord.Builder().setAudioFormat(in).setBufferSizeInBytes(Math.max(minIn, 16 * hop * 8))
                .setAudioPlaybackCaptureConfig(cfg).build();
            if (rec.getState() != AudioRecord.STATE_INITIALIZED) throw new Exception("Android refused the audio capture");

            autoMs = getSharedPreferences("untune-speed", MODE_PRIVATE).getFloat("reserve", 100f);
            int target = Math.round(reserve(set) * rate / 1000f);
            AudioFormat out = new AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_FLOAT).setSampleRate(rate)
                .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO).build();
            int minOut = AudioTrack.getMinBufferSize(rate, AudioFormat.CHANNEL_OUT_STEREO, AudioFormat.ENCODING_PCM_FLOAT);
            AudioTrack.Builder tb = new AudioTrack.Builder().setAudioFormat(out).setTransferMode(AudioTrack.MODE_STREAM)
                .setBufferSizeInBytes(Math.max(minOut, rate / 2 * 8))
                .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_ALARM)
                    .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                    .setAllowedCapturePolicy(AudioAttributes.ALLOW_CAPTURE_BY_NONE).build());
            track = tb.build();
            if (Build.VERSION.SDK_INT >= 31) track.setStartThresholdInFrames(Math.max(hop, target / 2));
            route();
            devices = new AudioDeviceCallback() {
                @Override
                public void onAudioDevicesAdded(AudioDeviceInfo[] d) {
                    route();
                }

                @Override
                public void onAudioDevicesRemoved(AudioDeviceInfo[] d) {
                    route();
                }
            };
            audio.registerAudioDeviceCallback(devices, main);

            rec.startRecording();                              // before the mute: the copy starts at full level
            keys = new BroadcastReceiver() {
                @Override
                public void onReceive(Context c, Intent i) {
                    Volumes.changed(LiveService.this, i);
                }
            };
            IntentFilter f = new IntentFilter("android.media.VOLUME_CHANGED_ACTION");
            f.addAction("android.media.STREAM_MUTE_CHANGED_ACTION");
            registerReceiver(keys, f);
            players = new AudioManager.AudioPlaybackCallback() {
                @Override
                public void onPlaybackConfigChanged(java.util.List<android.media.AudioPlaybackConfiguration> configs) {
                    synchronized (idle) {
                        idle.notifyAll();                       // something may have started: wake the audio thread
                    }
                }
            };
            audio.registerAudioPlaybackCallback(players, main);
            Volumes.take(this);
            stats.mediaMuted = true;
            loop(rec, rate, hop);
        } catch (Throwable e) {
            Log.e(TAG, "live", e);
            failure = "Live stopped: " + (e.getMessage() == null ? e.toString() : e.getMessage());
        } finally {
            if (keys != null) unregisterReceiver(keys);
            if (players != null) audio.unregisterAudioPlaybackCallback(players);
            Volumes.restore(this);
            if (devices != null) audio.unregisterAudioDeviceCallback(devices);
            if (rec != null) rec.release();
            if (track != null) track.release();
            track = null;
            try {
                if (loader != null) loader.join(3000);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            }
            model = stats.model;
            modelThreads = stats.threads;
            getSharedPreferences("untune-speed", MODE_PRIVATE).edit().putFloat("reserve", autoMs).apply();
            if (closing) closeModels();
            if (failure != null) finish(failure);
        }
    }

    /** The delay that hides uneven work of the phone, in ms: the user's, or found by itself (more after a gap, less when calm). */
    private float reserve(Settings set) {
        return set.bufferMs > 0 ? set.bufferMs : autoMs;
    }

    /** Tells Android how long a block may take, so the processor speeds up in time (Android 12 and newer). */
    private Object speedHint() {
        if (Build.VERSION.SDK_INT < 31) return null;
        try {
            android.os.PerformanceHintManager m = getSystemService(android.os.PerformanceHintManager.class);
            return m == null ? null : m.createHintSession(new int[] {Process.myTid()}, 7_000_000L);
        } catch (RuntimeException e) {
            return null;
        }
    }

    private void loop(AudioRecord rec, int rate, int hop) throws Exception {
        Object hint = speedHint();
        long calm = System.nanoTime(), raised = 0;
        float[] pcm = new float[hop * 2], mixed = new float[hop * 2];
        float[][] x = new float[2][hop], dry = new float[2][hop], y = new float[2][hop];
        Tone tone = new Tone(rate);
        long written = 0, start = System.nanoTime(), lastSound = start, lastTick = start, slowSince = 0;
        int baseUnderruns = 0;
        double inE = 0, outE = 0, msSum = 0;
        float msMax = 0, fill = -1;
        int count = 0, playRate = rate, quiet = 0;
        boolean playing = false;
        // bench testing only: "run-as my.iium.untune touch files/record" saves 40 s of what goes in and comes out
        java.io.File flag = new java.io.File(getFilesDir(), "record");
        java.nio.ByteBuffer dump = flag.exists() ? java.nio.ByteBuffer.allocate(40 * rate * 8).order(java.nio.ByteOrder.LITTLE_ENDIAN) : null;

        while (alive) {
            // Nothing has been playing for 3 s: stop capturing, stop playing and sleep until an app starts a sound.
            if (quiet > 3 * rate / hop && !mediaPlaying()) {
                rec.stop();
                track.pause();
                track.flush();
                stats.asleep = true;
                stats.state = "waiting";
                stats.inDb = stats.outDb = -100;
                long since = android.os.SystemClock.elapsedRealtime();
                while (alive && !mediaPlaying()) {
                    int off = Settings.current.autoOffMin;
                    if (off > 0 && android.os.SystemClock.elapsedRealtime() - since > off * 60_000L) {
                        pause("It had been quiet for " + off + " minutes.");
                        return;
                    }
                    Volumes.watch(this);
                    synchronized (idle) {
                        if (alive && !mediaPlaying()) idle.wait(2000);
                    }
                }
                if (!alive) return;
                rec.startRecording();
                stats.asleep = false;
                written = track.getPlaybackHeadPosition() & 0xffffffffL;
                baseUnderruns = track.getUnderrunCount();
                playing = false;
                fill = -1;
                quiet = 0;
                inE = outE = msSum = 0;
                msMax = 0;
                count = 0;
                lastTick = lastSound = System.nanoTime();
            }
            int got = 0;
            while (got < pcm.length && alive) {
                int k = rec.read(pcm, got, pcm.length - got, AudioRecord.READ_BLOCKING);
                if (k < 0) throw new Exception("audio capture error " + k);
                got += k;
            }
            if (!alive) break;
            Separator next = nextSeparator;
            if (next != null) {
                nextSeparator = null;
                separator.close();
                separator = next;
                slowSince = 0;
            }
            Settings set = Settings.current;
            long t0 = System.nanoTime();
            for (int i = 0; i < hop; i++) {
                float l = pcm[2 * i], r = pcm[2 * i + 1];
                inE += l * l + r * r;
                x[0][i] = l;
                x[1][i] = r;
            }
            Separator s = separator;
            s.strength = set.strength;
            s.gaps = set.gaps;
            s.watch = android.os.SystemClock.elapsedRealtime() - watched < 600;
            // Nothing is playing: rest the model (battery) and start it fresh when sound returns. Left running through
            // silence, it takes the first 0.15 s of the next sound for music.
            boolean silent = true;
            for (int i = 0; silent && i < pcm.length; i++) silent = Math.abs(pcm[i]) < 1e-6f;
            quiet = silent ? quiet + 1 : 0;
            if (quiet > 40) {
                if (quiet == 41) s.reset();
                for (float[] c : y) java.util.Arrays.fill(c, 0f);
            } else s.process(x, y);
            float ms = (System.nanoTime() - t0) / 1e6f;
            stats.bands = s.watch && quiet == 0 ? s : null;
            if (hint != null && Build.VERSION.SDK_INT >= 31 && ms > 0) ((android.os.PerformanceHintManager.Session) hint).reportActualWorkDuration((long) (ms * 1e6f));
            tone.run(y, dry, set, mixed);                       // dry is one block old, like y
            float[][] swap = dry;
            dry = x;
            x = swap;
            for (float v : mixed) outE += v * v;
            msSum += ms;
            msMax = Math.max(msMax, ms);
            count++;
            stats.blocks++;

            if (dump != null) {
                for (int i = 0; i < pcm.length && dump.remaining() >= 4; i++) {
                    dump.putShort((short) (32767 * Math.max(-1f, Math.min(1f, pcm[i]))));
                    dump.putShort((short) (32767 * mixed[i]));
                }
                if (dump.remaining() < 4) {
                    try (java.io.FileOutputStream f = new java.io.FileOutputStream(new java.io.File(getFilesDir(), "record.pcm"))) {
                        f.write(dump.array());
                    }
                    flag.delete();
                    dump = null;
                }
            }

            // play. The fill of the output buffer is held at the chosen delay by a tiny change of speed (under 0.6%)
            int target = Math.round(reserve(set) * rate / 1000f);
            if (!playing) {
                float[] pad = new float[target * 2];
                written += Math.max(0, track.write(pad, 0, pad.length, AudioTrack.WRITE_NON_BLOCKING)) / 2;
                track.play();
                playing = true;
            }
            long head = track.getPlaybackHeadPosition() & 0xffffffffL;
            float queued = written - head;
            if (queued > target + rate / 5f) {
                stats.dropped++;                                // far behind (the phone was busy): skip a block
            } else {
                int w = track.write(mixed, 0, mixed.length, AudioTrack.WRITE_NON_BLOCKING);
                if (w < 0) throw new Exception("audio output error " + w);
                written += w / 2;
            }
            int under = track.getUnderrunCount();
            if (under != baseUnderruns) {
                stats.gaps += under - baseUnderruns;
                baseUnderruns = under;
                if (System.nanoTime() - raised > 1_500_000_000L) {         // one busy moment can make several gaps: count it once
                    autoMs = Math.min(280f, autoMs + 25f);
                    raised = System.nanoTime();
                }
                calm = System.nanoTime();
                float[] pad = new float[Math.max(0, target - (int) queued) * 2];
                if (pad.length > 0) written += Math.max(0, track.write(pad, 0, pad.length, AudioTrack.WRITE_NON_BLOCKING)) / 2;
                fill = -1;
            }
            fill = fill < 0 ? queued : 0.98f * fill + 0.02f * queued;
            int wantRate = rate + Math.round(Math.max(-0.006f, Math.min(0.006f, (fill - target) / rate * 0.15f)) * rate);
            if (Math.abs(wantRate - playRate) >= 20) {
                track.setPlaybackRate(wantRate);
                playRate = wantRate;
            }

            long now = System.nanoTime();
            if (now - lastTick > 400_000_000L) {                // status for the page
                stats.inDb = db(inE, count * hop * 2);
                stats.outDb = db(outE, count * hop * 2);
                stats.msAvg = (float) (msSum / count);
                stats.msMax = msMax;
                stats.reserveMs = reserve(set);
                stats.delayMs = 2000f * hop / rate + 1000f * queued / rate + 1000f * trackLatency(rate);
                boolean sound = stats.inDb > -90;
                if (sound) lastSound = now;
                boolean music = audio.isMusicActive();
                stats.state = sound ? "on" : music && now - lastSound > 2_500_000_000L ? "blocked" : "waiting";
                // too slow for the big model: fall back to the small one before the sound breaks up
                if ("auto".equals(wantedModel) && "best".equals(stats.model) && stats.msAvg > 10.5f) {
                    if (slowSince == 0) slowSince = now;
                    else if (now - slowSince > 2_000_000_000L) {
                        tooSlow(this);
                        changeModel("light");
                    }
                } else slowSince = 0;
                inE = outE = msSum = 0;
                msMax = 0;
                count = 0;
                lastTick = now;
                Volumes.watch(this);
                if (now - calm > 30_000_000_000L) {
                    autoMs = Math.max(80f, autoMs * 0.93f);
                    calm = now;
                }
            }
        }
        stats.bands = null;
        if (hint != null && Build.VERSION.SDK_INT >= 31) ((android.os.PerformanceHintManager.Session) hint).close();
        track.pause();
        track.flush();
    }

    /** Is an app playing something that can be captured? (Android lists only the players that are running.) */
    private boolean mediaPlaying() {
        for (android.media.AudioPlaybackConfiguration p : audio.getActivePlaybackConfigurations()) {
            int u = p.getAudioAttributes().getUsage();
            if (u == AudioAttributes.USAGE_MEDIA || u == AudioAttributes.USAGE_GAME || u == AudioAttributes.USAGE_UNKNOWN) return true;
        }
        return false;
    }

    private final android.media.AudioTimestamp stamp = new android.media.AudioTimestamp();

    /** Delay from the output buffer to the speaker, in seconds (0 when Android does not say). */
    private float trackLatency(int rate) {
        AudioTrack t = track;
        if (t == null || !t.getTimestamp(stamp)) return 0f;
        long head = t.getPlaybackHeadPosition() & 0xffffffffL;
        float s = (head - stamp.framePosition) / (float) rate - (System.nanoTime() - stamp.nanoTime) / 1e9f;
        return Math.max(0f, Math.min(1f, s));
    }

    /** Alarms play on the speaker and the headset together by default: choose the headset when there is one. */
    private void route() {
        AudioTrack t = track;
        if (t == null) return;
        AudioDeviceInfo pick = null;
        int rank = 0;
        for (AudioDeviceInfo d : audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS)) {
            int r;
            switch (d.getType()) {
                case AudioDeviceInfo.TYPE_WIRED_HEADPHONES:
                case AudioDeviceInfo.TYPE_WIRED_HEADSET:
                case AudioDeviceInfo.TYPE_USB_HEADSET:
                case AudioDeviceInfo.TYPE_USB_DEVICE:
                    r = 3;
                    break;
                case AudioDeviceInfo.TYPE_BLUETOOTH_A2DP:
                case 26:                                        // TYPE_BLE_HEADSET
                case 27:                                        // TYPE_BLE_SPEAKER
                    r = 4;
                    break;
                case AudioDeviceInfo.TYPE_BUILTIN_SPEAKER:
                    r = 1;
                    break;
                default:
                    r = 0;
            }
            if (r > rank) {
                rank = r;
                pick = d;
            }
        }
        if (pick != null) {
            t.setPreferredDevice(pick);
            if (device != pick.getType()) {
                device = pick.getType();
                Volumes.apply(this);
            }
            stats.route = rank == 4 ? "Bluetooth" : rank == 3 ? "Headphones" : "Phone speaker";
        }
    }

    // ------------------------------------------------------------------ settings and tone
    static final class Settings {
        static volatile Settings current = new Settings();
        String model = "auto";
        float removal = 1f, strength = 0f, gaps = 0.7f;         // 0 to 1
        float gain = 1f, clarityDb = 0f, lowCut = 0f;           // linear, dB, Hz
        int bufferMs = 0, autoOffMin = 10;                      // 0: automatic
        boolean original;                                       // A/B: hear the original
        private static boolean loaded;

        /** The settings are kept outside the page too: the tile and the notification start Live without it. */
        void save(Context c) {
            loaded = true;
            c.getSharedPreferences("untune-settings", MODE_PRIVATE).edit().putString("model", model).putFloat("removal", removal).putFloat("strength", strength)
                .putFloat("gaps", gaps).putFloat("gain", gain).putFloat("clarity", clarityDb).putFloat("lowCut", lowCut).putInt("buffer", bufferMs)
                .putInt("autoOff", autoOffMin).apply();
        }

        static void load(Context c) {
            if (loaded) return;
            loaded = true;
            SharedPreferences p = c.getSharedPreferences("untune-settings", MODE_PRIVATE);
            Settings s = new Settings();
            s.model = p.getString("model", s.model);
            s.removal = p.getFloat("removal", s.removal);
            s.strength = p.getFloat("strength", s.strength);
            s.gaps = p.getFloat("gaps", s.gaps);
            s.gain = p.getFloat("gain", s.gain);
            s.clarityDb = p.getFloat("clarity", s.clarityDb);
            s.lowCut = p.getFloat("lowCut", s.lowCut);
            s.bufferMs = p.getInt("buffer", s.bufferMs);
            s.autoOffMin = p.getInt("autoOff", s.autoOffMin);
            current = s;
        }
    }

    /** Mixes voice and original, then low cut, voice clarity, volume and a soft limiter. */
    static final class Tone {
        private final int rate;
        private float lowCut = -1, clarity = -1, wet = -1;
        private final float[] hp = new float[5], pk = new float[5];
        private final float[][] hpS = new float[2][2], pkS = new float[2][2];

        Tone(int rate) {
            this.rate = rate;
        }

        private static float step(float[] k, float[] s, float x) {
            float y = k[0] * x + s[0];
            s[0] = k[1] * x - k[3] * y + s[1];
            s[1] = k[2] * x - k[4] * y;
            return y;
        }

        void run(float[][] voice, float[][] dry, Settings set, float[] out) {
            if (set.lowCut != lowCut) {
                lowCut = set.lowCut;
                double w = 2 * Math.PI * Math.max(20, lowCut) / rate, c = Math.cos(w), a = Math.sin(w) / 1.4142, a0 = 1 + a;
                hp[0] = hp[2] = (float) ((1 + c) / 2 / a0);
                hp[1] = (float) (-(1 + c) / a0);
                hp[3] = (float) (-2 * c / a0);
                hp[4] = (float) ((1 - a) / a0);
            }
            if (set.clarityDb != clarity) {
                clarity = set.clarityDb;
                double g = Math.pow(10, clarity / 40), w = 2 * Math.PI * 3000 / rate, c = Math.cos(w), a = Math.sin(w) / 1.6, a0 = 1 + a / g;
                pk[0] = (float) ((1 + a * g) / a0);
                pk[1] = pk[3] = (float) (-2 * c / a0);
                pk[2] = (float) ((1 - a * g) / a0);
                pk[4] = (float) ((1 - a / g) / a0);
            }
            float goal = set.original ? 0f : set.removal;
            if (wet < 0) wet = goal;
            int n = voice[0].length;
            float d = (goal - wet) / n;
            boolean cut = lowCut > 25 && !set.original, clear = clarity > 0.05f && !set.original;
            for (int i = 0; i < n; i++) {
                wet += d;
                for (int c = 0; c < 2; c++) {
                    float v = wet * voice[c][i] + (1 - wet) * dry[c][i];
                    if (cut) v = step(hp, hpS[c], v);
                    if (clear) v = step(pk, pkS[c], v);
                    v *= set.gain;
                    float a = Math.abs(v);
                    if (a > 0.8f) v = Math.signum(v) * (0.8f + 0.2f * (float) Math.tanh((a - 0.8f) / 0.2f));
                    out[2 * i + c] = v;
                }
            }
            wet = goal;
        }
    }

    // ------------------------------------------------------------------ phone volumes
    /**
     * Media stays muted while Live is on, and the voice plays at the loudness the same media level would have. The level
     * can be changed with the volume keys, the phone's media slider, the slider in UnTune and the notification buttons.
     * The old volumes are written to disk first, so they can be put back even after a crash.
     */
    static final class Volumes {
        private static boolean taken;
        private static int level, heard, max = 15;             // the voice; the media level Android last told us; its maximum
        private static long ignoreUntil;

        private static SharedPreferences prefs(Context c) {
            return c.getSharedPreferences("untune-volumes", Context.MODE_PRIVATE);
        }

        private static AudioManager am(Context c) {
            return (AudioManager) c.getSystemService(AUDIO_SERVICE);
        }

        private static int step() {
            return Math.max(1, Math.round(max / 15f));          // some phones have 30 or 150 steps
        }

        static synchronized void take(Context c) {
            AudioManager a = am(c);
            max = a.getStreamMaxVolume(AudioManager.STREAM_MUSIC);
            boolean was = a.isStreamMute(AudioManager.STREAM_MUSIC);
            int media = a.getStreamVolume(AudioManager.STREAM_MUSIC);
            prefs(c).edit().putBoolean("taken", true).putBoolean("wasMuted", was).putInt("media", media)
                .putInt("alarm", a.getStreamVolume(AudioManager.STREAM_ALARM)).commit();
            level = heard = media > 0 ? media : max / 3;
            taken = true;
            mute(a);
            apply(c);
        }

        private static void mute(AudioManager a) {
            a.adjustStreamVolume(AudioManager.STREAM_MUSIC, AudioManager.ADJUST_MUTE, 0);
        }

        private static void setAlarm(AudioManager a, int v) {
            try {
                if (a.getStreamVolume(AudioManager.STREAM_ALARM) != v) a.setStreamVolume(AudioManager.STREAM_ALARM, v, 0);
            } catch (SecurityException e) {                     // Do Not Disturb forbids it: keep the current level
                Log.w(TAG, "alarm volume", e);
            }
        }

        private static float db(AudioManager a, int stream, int index, int device) {
            float d = Float.NaN;
            try {
                d = a.getStreamVolumeDb(stream, index, device);
            } catch (IllegalArgumentException e) {
                Log.w(TAG, "volume curve", e);
            }
            return Float.isNaN(d) || Float.isInfinite(d) ? -50f * (1f - index / (float) a.getStreamMaxVolume(stream)) : d;
        }

        /** Play the voice as loud as media at this level: the nearest alarm level at or above it, trimmed on our own track. */
        private static synchronized void apply(Context c) {
            LiveService s = running;
            AudioTrack t = s == null ? null : s.track;
            if (!taken || t == null) return;
            AudioManager a = am(c);
            float gain = 0f;
            if (level > 0) {
                int dev = s.device, alarmMax = a.getStreamMaxVolume(AudioManager.STREAM_ALARM), k = 1;
                float want = db(a, AudioManager.STREAM_MUSIC, level, dev);
                // Bluetooth headsets usually follow the media level themselves, so only half of it is applied here
                if (dev == AudioDeviceInfo.TYPE_BLUETOOTH_A2DP || dev == 26 || dev == 27) want /= 2;
                while (k < alarmMax && db(a, AudioManager.STREAM_ALARM, k, dev) < want) k++;
                setAlarm(a, k);
                gain = (float) Math.pow(10, (want - db(a, AudioManager.STREAM_ALARM, Math.max(1, a.getStreamVolume(AudioManager.STREAM_ALARM)), dev)) / 20);
            }
            t.setVolume(Math.min(1f, gain));
            stats.volume = level / (float) max;
            prefs(c).edit().putInt("media", level).apply();
            s.volumeChanged(level, max);
        }

        /** A new level from UnTune's own slider, its notification or the volume panel of its session. */
        static synchronized void set(Context c, float part, int steps) {
            if (!taken) return;
            level = Math.max(0, Math.min(max, steps == 0 ? Math.round(part * max) : level + steps * step()));
            if (level > 0 && level != heard) {                  // keep Android's media level the same, so the keys go on from here
                AudioManager a = am(c);
                ignoreUntil = android.os.SystemClock.elapsedRealtime() + 400;
                heard = level;
                a.setStreamVolume(AudioManager.STREAM_MUSIC, level, 0);
                mute(a);
            }
            apply(c);
        }

        /** Android says the media level changed: a volume key or the phone's slider. */
        static synchronized void changed(Context c, Intent i) {
            if (!taken) return;
            if (i.hasExtra("android.media.EXTRA_VOLUME_STREAM_TYPE")
                && i.getIntExtra("android.media.EXTRA_VOLUME_STREAM_TYPE", -1) != AudioManager.STREAM_MUSIC) return;
            if (watch(c)) return;                               // it was unmuted: watch() has read the level
            int now = i.getIntExtra("android.media.EXTRA_VOLUME_STREAM_VALUE", -1);
            int was = i.getIntExtra("android.media.EXTRA_PREV_VOLUME_STREAM_VALUE", -1);
            if (android.os.SystemClock.elapsedRealtime() < ignoreUntil) return;
            // some phones report level 0 simply because the stream is muted: only a step down from 1 means "off"
            if (now > 0 && now != heard) moved(c, now);
            else if (now == 0 && was > 0 && was <= step()) moved(c, 0);          // (quick presses are merged: was may not be heard)
        }

        private static void moved(Context c, int now) {
            heard = now;
            level = now;
            apply(c);
        }

        /** Media must stay muted. Whoever unmuted it did so with the keys or the slider: take that level for the voice. */
        static synchronized boolean watch(Context c) {
            if (!taken) return false;
            AudioManager a = am(c);
            NotificationManager nm = (NotificationManager) c.getSystemService(NOTIFICATION_SERVICE);
            stats.dnd = nm.getCurrentInterruptionFilter() == NotificationManager.INTERRUPTION_FILTER_NONE;
            if (a.isStreamMute(AudioManager.STREAM_MUSIC)) return false;
            int now = a.getStreamVolume(AudioManager.STREAM_MUSIC);
            if (now > 0) mute(a);
            if (android.os.SystemClock.elapsedRealtime() < ignoreUntil) return true;
            moved(c, now == heard && now > 0 ? Math.min(max, now + step()) : now);
            return true;
        }

        static synchronized void restore(Context c) {
            taken = false;
            SharedPreferences p = prefs(c);
            if (!p.getBoolean("taken", false)) return;
            AudioManager a = am(c);
            if (!p.getBoolean("wasMuted", false)) {
                a.adjustStreamVolume(AudioManager.STREAM_MUSIC, AudioManager.ADJUST_UNMUTE, 0);
                try {
                    a.setStreamVolume(AudioManager.STREAM_MUSIC, p.getInt("media", 5), 0);       // the level the user last chose
                } catch (SecurityException e) {
                    Log.w(TAG, "media volume", e);
                }
            }
            setAlarm(a, p.getInt("alarm", 5));
            p.edit().putBoolean("taken", false).commit();
            stats.mediaMuted = false;
        }
    }
}
