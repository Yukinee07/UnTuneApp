package my.iium.testplayer;

import android.app.Activity;
import android.content.Intent;
import android.media.AudioAttributes;
import android.media.MediaPlayer;
import android.os.Bundle;

/** Loops files/clip.wav as ordinary media, like a video app. "-e cmd stop" stops it. */
public class Play extends Activity {
    static MediaPlayer p;
    static android.media.session.MediaSession m;
    @Override public void onCreate(Bundle b) {
        super.onCreate(b);
        setVolumeControlStream(android.media.AudioManager.STREAM_MUSIC);
        go(getIntent());
    }
    @Override public void onNewIntent(Intent i) { go(i); }
    void go(Intent i) {
        if (p != null) { p.release(); p = null; }
        if ("stop".equals(i.getStringExtra("cmd"))) return;
        try {
            p = new MediaPlayer();
            p.setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MOVIE)
                .setAllowedCapturePolicy("blocked".equals(i.getStringExtra("cmd")) ? AudioAttributes.ALLOW_CAPTURE_BY_NONE : AudioAttributes.ALLOW_CAPTURE_BY_ALL).build());
            p.setDataSource(getFilesDir() + "/clip.wav");
            p.setLooping(true); p.prepare(); p.start();
        } catch (Exception e) { android.util.Log.e("TestPlayer", "play", e); }
    }
}
