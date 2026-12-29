package my.iium.untune;

import android.Manifest;
import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.os.Build;
import android.util.Base64;
import android.util.Log;
import androidx.activity.result.ActivityResult;
import com.getcapacitor.JSArray;
import com.getcapacitor.JSObject;
import com.getcapacitor.PermissionState;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.ActivityCallback;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.getcapacitor.annotation.Permission;
import com.getcapacitor.annotation.PermissionCallback;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.ShortBuffer;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** Connects the page to Live (LiveService) and runs file cleaning with the native engine. */
@CapacitorPlugin(
    name = "UnTuneLive",
    permissions = {
        @Permission(alias = "audio", strings = { Manifest.permission.RECORD_AUDIO }),
        @Permission(alias = "notes", strings = { "android.permission.POST_NOTIFICATIONS" })
    }
)
public class UnTuneLivePlugin extends Plugin {

    private final ExecutorService work = Executors.newSingleThreadExecutor();
    private Separator file;
    private volatile int job;

    @Override
    public void load() {
        LiveService.Settings.load(getContext());
        if (LiveService.running == null) LiveService.Volumes.restore(getContext());    // the last run was killed
        getActivity().setVolumeControlStream(android.media.AudioManager.STREAM_MUSIC); // the keys mean media everywhere
    }

    private static boolean supported() {
        return Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q;
    }

    private void apply(PluginCall c) {
        LiveService.Settings old = LiveService.Settings.current, s = new LiveService.Settings();
        s.model = c.getString("model", old.model);
        s.removal = unit(c.getDouble("removal"), old.removal);
        s.strength = unit(c.getDouble("strength"), old.strength);
        s.gaps = unit(c.getDouble("gaps"), old.gaps);
        s.gain = (float) Math.pow(10, range(c.getDouble("volumeDb"), 20 * Math.log10(old.gain), -20, 15) / 20);
        s.clarityDb = (float) range(c.getDouble("clarityDb"), old.clarityDb, 0, 9);
        s.lowCut = (float) range(c.getDouble("lowCut"), old.lowCut, 0, 400);
        s.bufferMs = (int) range(c.getDouble("bufferMs"), old.bufferMs, 0, 400);
        s.original = c.getBoolean("original", old.original);
        s.autoOffMin = (int) range(c.getDouble("autoOffMin"), old.autoOffMin, 0, 120);
        LiveService.Settings.current = s;
        s.save(getContext());
        LiveService r = LiveService.running;
        if (r != null) r.changeModel(s.model);
    }

    private static double range(Double v, double old, double lo, double hi) {
        return v == null || v.isNaN() ? old : Math.max(lo, Math.min(hi, v));
    }

    private static float unit(Double v, float old) {
        return (float) range(v, old, 0, 1);
    }

    @PluginMethod
    public void info(PluginCall call) {
        JSObject r = new JSObject();
        r.put("sdk", Build.VERSION.SDK_INT);
        r.put("supported", supported());
        r.put("phone", Build.MANUFACTURER + " " + Build.MODEL);
        r.put("unlocked", supported() && Access.unlocked(getContext()));
        r.put("cores", Runtime.getRuntime().availableProcessors());
        call.resolve(r);
    }

    /** The bars of Android in the colours of the page. The clock and battery icons: dark on the light theme, light on the dark theme. */
    @PluginMethod
    public void bars(PluginCall call) {
        final boolean dark = call.getBoolean("dark", false);
        getActivity().runOnUiThread(() -> {
            android.view.Window w = getActivity().getWindow();
            androidx.core.view.WindowInsetsControllerCompat c = androidx.core.view.WindowCompat.getInsetsController(w, w.getDecorView());
            c.setAppearanceLightStatusBars(!dark);
            c.setAppearanceLightNavigationBars(!dark);
            int ground = dark ? 0xFF0B3A2E : 0xFFCFEEDE;
            getBridge().getWebView().setBackgroundColor(ground);
            if (android.os.Build.VERSION.SDK_INT < 35) {             // from Android 15 on the page itself is behind the bars
                w.setStatusBarColor(dark ? 0xFF0F4A3A : 0xFFDFF5EA);
                w.setNavigationBarColor(android.os.Build.VERSION.SDK_INT < 26 ? 0xFF0B3A2E : ground);
            }
            call.resolve();
        });
    }

    @PluginMethod
    public void set(PluginCall call) {
        apply(call);
        call.resolve();
    }

    @PluginMethod
    public void start(PluginCall call) {
        if (!supported()) {
            call.reject("Cleaning other apps needs Android 10 or newer.", "OLD");
            return;
        }
        apply(call);
        LiveService r = LiveService.running;
        if (r != null && r.resume()) {                          // still has Android's permission: no question
            call.resolve();
            return;
        }
        if (getPermissionState("audio") != PermissionState.GRANTED) requestPermissionForAlias("audio", call, "afterAudio");
        else afterAudio(call);
    }

    @PermissionCallback
    private void afterAudio(PluginCall call) {
        if (getPermissionState("audio") != PermissionState.GRANTED) {
            call.reject("Audio recording is not allowed.", "DENIED");
        } else if (Build.VERSION.SDK_INT >= 33 && getPermissionState("notes") == PermissionState.PROMPT) {
            requestPermissionForAlias("notes", call, "afterNotes");         // optional: the Stop button in the notification
        } else afterNotes(call);
    }

    @PermissionCallback
    private void afterNotes(PluginCall call) {
        startActivityForResult(call, Access.question(getContext()), "afterConsent");
    }

    @ActivityCallback
    private void afterConsent(PluginCall call, ActivityResult result) {
        if (call == null) return;
        if (result.getResultCode() != Activity.RESULT_OK || result.getData() == null) {
            call.reject("The audio capture was not allowed.", "CONSENT");
            return;
        }
        Access.begin(getContext(), result.getData());
        call.resolve();
    }

    /** Stops removing the music. Android's permission stays, so the next start does not ask. */
    @PluginMethod
    public void stop(PluginCall call) {
        LiveService r = LiveService.running;
        if (r != null) r.pause(null);
        call.resolve();
    }

    /** Gives the permission back too. */
    @PluginMethod
    public void off(PluginCall call) {
        LiveService r = LiveService.running;
        if (r != null) r.finish(null);
        call.resolve();
    }

    /** level 0 to 1: how loud the voice is while Live is on (the same scale as the phone's media volume). */
    @PluginMethod
    public void volume(PluginCall call) {
        Double v = call.getDouble("level");
        if (v != null) LiveService.Volumes.set(getContext(), (float) Math.max(0, Math.min(1, v)), 0);
        call.resolve();
    }

    @PluginMethod
    public void status(PluginCall call) {
        LiveService.watched = android.os.SystemClock.elapsedRealtime();
        LiveService.Stats s = LiveService.stats;
        JSObject r = new JSObject();
        r.put("state", s.state);
        r.put("error", s.error);
        r.put("note", s.note);
        r.put("volume", s.volume);
        r.put("asleep", s.asleep);
        r.put("model", s.model);
        r.put("threads", s.threads);
        r.put("route", s.route);
        r.put("inDb", s.inDb);
        r.put("outDb", s.outDb);
        r.put("msAvg", s.msAvg);
        r.put("msMax", s.msMax);
        r.put("delayMs", s.delayMs);
        r.put("reserveMs", s.reserveMs);
        r.put("gaps", s.gaps);
        r.put("dropped", s.dropped);
        r.put("blocks", s.blocks);
        r.put("switched", s.switched);
        r.put("dnd", s.dnd);
        Separator p = s.bands;
        float[] in = p == null ? null : p.shownIn, voice = p == null ? null : p.shownVoice;
        if (in != null && voice != null) {
            JSArray a = new JSArray(), b = new JSArray();
            for (int i = 0; i < in.length; i++) {
                a.put((Object) (Math.round(in[i] * 1e6) / 1e6));
                b.put((Object) (Math.round(voice[i] * 1e6) / 1e6));
            }
            r.put("bandsIn", a);
            r.put("bandsVoice", b);
        }
        call.resolve(r);
    }

    // ------------------------------------------------------------------ files: 16-bit stereo PCM in, 16-bit stereo PCM out
    @PluginMethod
    public void fileOpen(PluginCall call) {
        final boolean light = "standard".equals(call.getString("quality"));
        final float strength = unit(call.getDouble("strength"), 0), gaps = unit(call.getDouble("gaps"), 0);
        final int id = ++job;
        work.execute(() -> {
            try {
                if (file != null) file.close();
                file = null;
                file = new Separator(getContext().getAssets(), light ? "untune_light_v19_int8" : "untune_v19_core_int8",
                    light ? 1 : Math.max(1, Math.min(4, Runtime.getRuntime().availableProcessors() / 2)));
                file.strength = strength;
                file.gaps = gaps;
                JSObject r = new JSObject();
                r.put("id", id);
                call.resolve(r);
            } catch (Throwable e) {
                Log.e(LiveService.TAG, "file", e);
                call.reject("The model could not be loaded: " + e.getMessage(), "model");
            }
        });
    }

    /** data: base64 of whole blocks (512 stereo frames each). Returns the voice, one block late. */
    @PluginMethod
    public void fileChunk(PluginCall call) {
        final Integer id = call.getInt("id");
        final String data = call.getString("data", "");
        work.execute(() -> {
            if (id == null || id != job || file == null) {
                call.reject("cancelled", "cancelled");
                return;
            }
            try {
                byte[] raw = Base64.decode(data, Base64.DEFAULT);
                ShortBuffer b = ByteBuffer.wrap(raw).order(ByteOrder.LITTLE_ENDIAN).asShortBuffer();
                int hop = file.hop, blocks = b.remaining() / 2 / hop;
                float[][] x = new float[2][hop], y = new float[2][hop];
                for (int k = 0, o = 0; k < blocks; k++) {
                    int p = k * hop * 2;
                    for (int i = 0; i < hop; i++) {
                        x[0][i] = b.get(p + 2 * i) / 32768f;
                        x[1][i] = b.get(p + 2 * i + 1) / 32768f;
                    }
                    file.process(x, y);
                    for (int i = 0; i < hop; i++) for (int c = 0; c < 2; c++) {
                        b.put(o++, (short) Math.max(-32768, Math.min(32767, Math.round(y[c][i] * 32768f))));
                    }
                }
                JSObject r = new JSObject();
                r.put("data", Base64.encodeToString(raw, Base64.NO_WRAP));
                call.resolve(r);
            } catch (Throwable e) {
                Log.e(LiveService.TAG, "chunk", e);
                call.reject(String.valueOf(e.getMessage()), e instanceof OutOfMemoryError ? "memory" : "run");
            }
        });
    }

    @PluginMethod
    public void fileClose(PluginCall call) {
        job++;
        work.execute(() -> {
            try {
                if (file != null) file.close();
            } catch (Exception e) {
                Log.w(LiveService.TAG, "close", e);
            }
            file = null;
            call.resolve();
        });
    }
}
