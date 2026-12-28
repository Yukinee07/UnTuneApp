package my.iium.untune;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Bundle;

/** An invisible step between the quick settings tile and Live: only an activity may ask Android for the sound. */
public class AskActivity extends Activity {

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            startActivity(new Intent(this, MainActivity.class));      // never used before: the app explains and asks
            finish();
        } else if (b == null) startActivityForResult(Access.question(this), 1);
    }

    @Override
    protected void onActivityResult(int request, int result, Intent answer) {
        if (result == RESULT_OK && answer != null) Access.begin(this, answer);
        finish();
        overridePendingTransition(0, 0);
    }
}
