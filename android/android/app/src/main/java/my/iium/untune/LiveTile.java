package my.iium.untune;

import android.annotation.SuppressLint;
import android.annotation.TargetApi;
import android.app.PendingIntent;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.os.Build;
import android.service.quicksettings.Tile;
import android.service.quicksettings.TileService;

/** The UnTune button in the quick settings of the phone: one tap starts or stops removing the music, from any app. */
@TargetApi(Build.VERSION_CODES.Q)
public class LiveTile extends TileService {

    static void refresh(Context c) {
        try {
            requestListeningState(c, new ComponentName(c, LiveTile.class));
        } catch (RuntimeException e) {
            android.util.Log.w(LiveService.TAG, "tile", e);
        }
    }

    private static boolean on() {
        String s = LiveService.stats.state;
        return LiveService.running != null && !"off".equals(s) && !"ready".equals(s) && !"error".equals(s);
    }

    @Override
    public void onStartListening() {
        Tile t = getQsTile();
        if (t == null) return;
        t.setState(on() ? Tile.STATE_ACTIVE : Tile.STATE_INACTIVE);
        t.setSubtitle(on() ? "Removing music" : "Off");
        t.updateTile();
    }

    @SuppressLint("StartActivityAndCollapseDeprecated")
    @Override
    public void onClick() {
        LiveService r = LiveService.running;
        if (on()) r.pause(null);
        else if (r == null || !r.resume()) {
            Intent i = new Intent(this, AskActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            if (Build.VERSION.SDK_INT >= 34) startActivityAndCollapse(PendingIntent.getActivity(this, 9, i, PendingIntent.FLAG_IMMUTABLE));
            else startActivityAndCollapse(i);
        }
    }
}
