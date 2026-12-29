package my.iium.untune;

import android.os.Bundle;
import com.getcapacitor.BridgeActivity;

/**
 * UnTune runs as a web app inside Capacitor's WebView (assets bundled in the APK, fully offline).
 *
 * Live: LiveService captures what other apps play, removes the music natively and plays the voice (UnTuneLivePlugin).
 * Microphone (an advanced option): getUserMedia; Capacitor asks Android for RECORD_AUDIO at that moment.
 * File picker: BridgeWebChromeClient.onShowFileChooser opens the system picker for the file input.
 * Saving results: handled by UnTuneSavePlugin (blob downloads do nothing in a plain WebView).
 */
public class MainActivity extends BridgeActivity {

    @Override
    public void onCreate(Bundle savedInstanceState) {
        registerPlugin(UnTuneSavePlugin.class);
        registerPlugin(UnTuneLivePlugin.class);
        super.onCreate(savedInstanceState);
        if (getBridge() != null) getBridge().getWebView().setBackgroundColor(getColor(R.color.ground));      // no white flash before the page is painted
    }
}
