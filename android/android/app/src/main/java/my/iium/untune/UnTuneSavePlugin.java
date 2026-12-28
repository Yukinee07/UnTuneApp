package my.iium.untune;

import android.content.ContentResolver;
import android.content.ContentValues;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.provider.MediaStore;
import android.util.Base64;
import android.webkit.WebView;
import android.widget.Toast;
import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.WebViewListener;
import com.getcapacitor.annotation.CapacitorPlugin;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.UUID;

/**
 * Saves files that the web app offers as a download.
 *
 * Inside an Android WebView, clicking an anchor with a blob: URL and a download attribute does nothing.
 * This plugin injects a small script that catches those clicks, streams the blob to native code in
 * base64 chunks and writes it to the phone's Downloads/UnTune folder (MediaStore on Android 10+,
 * the app's own external Downloads folder on older versions, which needs no storage permission).
 */
@CapacitorPlugin(name = "UnTuneSave")
public class UnTuneSavePlugin extends Plugin {

    private static final String INTERCEPTOR =
        "(function(){" +
        "if(window.__untuneSaveHook)return;window.__untuneSaveHook=true;" +
        "var CHUNK=3*1024*1024;" +
        "function b64(blob){return new Promise(function(res,rej){var r=new FileReader();" +
        "r.onload=function(){var s=r.result;res(s.substring(s.indexOf(',')+1));};r.onerror=rej;r.readAsDataURL(blob);});}" +
        "async function save(href,name){" +
        "var blob=await (await fetch(href)).blob();" +
        "var P=function(m,o){return window.Capacitor.nativePromise('UnTuneSave',m,o);};" +
        "var id=(await P('begin',{name:name})).id;" +
        "for(var i=0;i<blob.size;i+=CHUNK){await P('append',{id:id,data:await b64(blob.slice(i,i+CHUNK))});}" +
        "return P('finish',{id:id,name:name,mime:blob.type||'application/octet-stream'});}" +
        "document.addEventListener('click',function(e){" +
        "var a=e.target&&e.target.closest?e.target.closest('a[download]'):null;" +
        "if(!a||!/^(blob:|data:)/.test(a.href))return;" +
        "e.preventDefault();e.stopPropagation();" +
        "save(a.href,a.getAttribute('download')||'UnTune.wav').catch(function(err){alert('Could not save the file: '+(err&&err.message||err));});" +
        "},true);" +
        "})();";

    @Override
    public void load() {
        bridge.addWebViewListener(
            new WebViewListener() {
                @Override
                public void onPageLoaded(WebView webView) {
                    webView.evaluateJavascript(INTERCEPTOR, null);
                }
            }
        );
    }

    private File tempFile(String id) {
        return new File(getContext().getCacheDir(), "untune-save-" + id + ".part");
    }

    @PluginMethod
    public void begin(PluginCall call) {
        String id = UUID.randomUUID().toString();
        File f = tempFile(id);
        if (f.exists() && !f.delete()) {
            call.reject("cannot reset temp file");
            return;
        }
        JSObject ret = new JSObject();
        ret.put("id", id);
        call.resolve(ret);
    }

    @PluginMethod
    public void append(PluginCall call) {
        String id = call.getString("id");
        String data = call.getString("data", "");
        if (id == null || id.contains("/") || id.contains("\\")) {
            call.reject("bad id");
            return;
        }
        try (FileOutputStream out = new FileOutputStream(tempFile(id), true)) {
            out.write(Base64.decode(data, Base64.DEFAULT));
            call.resolve();
        } catch (Exception e) {
            call.reject("write failed: " + e.getMessage());
        }
    }

    @PluginMethod
    public void finish(PluginCall call) {
        String id = call.getString("id");
        String name = call.getString("name", "UnTune.wav").replaceAll("[\\\\/:*?\"<>|]", "_");
        String mime = call.getString("mime", "application/octet-stream");
        if (id == null || id.contains("/") || id.contains("\\")) {
            call.reject("bad id");
            return;
        }
        File src = tempFile(id);
        String where;
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                ContentResolver cr = getContext().getContentResolver();
                ContentValues v = new ContentValues();
                v.put(MediaStore.MediaColumns.DISPLAY_NAME, name);
                v.put(MediaStore.MediaColumns.MIME_TYPE, mime);
                v.put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/UnTune");
                Uri uri = cr.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v);
                if (uri == null) throw new Exception("MediaStore refused the file");
                try (InputStream in = new FileInputStream(src); OutputStream out = cr.openOutputStream(uri)) {
                    copy(in, out);
                }
                where = "Downloads/UnTune/" + name;
            } else {
                File dir = new File(getContext().getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), "UnTune");
                if (!dir.exists() && !dir.mkdirs()) throw new Exception("cannot create " + dir);
                File dst = new File(dir, name);
                try (InputStream in = new FileInputStream(src); OutputStream out = new FileOutputStream(dst)) {
                    copy(in, out);
                }
                where = dst.getAbsolutePath();
            }
        } catch (Exception e) {
            src.delete();
            call.reject("save failed: " + e.getMessage());
            return;
        }
        src.delete();
        final String msg = "Saved to " + where;
        getActivity().runOnUiThread(() -> Toast.makeText(getContext(), msg, Toast.LENGTH_LONG).show());
        JSObject ret = new JSObject();
        ret.put("path", where);
        call.resolve(ret);
    }

    private static void copy(InputStream in, OutputStream out) throws Exception {
        if (out == null) throw new Exception("no output stream");
        byte[] buf = new byte[1 << 16];
        int n;
        while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
    }
}
