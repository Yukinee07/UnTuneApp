package my.iium.untune;

import android.app.AppOpsManager;
import android.content.Context;
import android.content.Intent;
import android.media.projection.MediaProjectionConfig;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Process;

/** Android's permission to hear other apps. It has no question of its own for sound: it asks to share the screen. */
final class Access {

    private Access() {}

    /** True after the one-time setup from a computer (UnTune-Phone-Setup.bat): Android then agrees without asking. */
    static boolean unlocked(Context c) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return false;
        AppOpsManager m = (AppOpsManager) c.getSystemService(Context.APP_OPS_SERVICE);
        try {
            return m.unsafeCheckOpNoThrow("android:project_media", Process.myUid(), c.getPackageName()) == AppOpsManager.MODE_ALLOWED;
        } catch (RuntimeException e) {
            return false;
        }
    }

    /** Android's question. The whole phone, not one app: capturing a single app's window would leave the others out. */
    static Intent question(Context c) {
        MediaProjectionManager m = (MediaProjectionManager) c.getSystemService(Context.MEDIA_PROJECTION_SERVICE);
        return Build.VERSION.SDK_INT >= 34 ? m.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay()) : m.createScreenCaptureIntent();
    }

    /** Starts Live with Android's answer. */
    static void begin(Context c, Intent answer) {
        LiveService.stats = new LiveService.Stats();
        LiveService.stats.state = "starting";
        c.startForegroundService(new Intent(c, LiveService.class).putExtra(LiveService.CONSENT, answer));
    }
}
