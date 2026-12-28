package my.iium.untune;

import ai.onnxruntime.OnnxTensor;
import ai.onnxruntime.OrtEnvironment;
import ai.onnxruntime.OrtSession;
import android.content.res.AssetManager;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import java.nio.charset.StandardCharsets;
import java.util.Collections;
import java.util.HashMap;
import java.util.Map;
import org.json.JSONArray;
import org.json.JSONObject;

/**
 * Streaming voice separation with ONNX Runtime. The same steps as untune-runtime.js and phone/runtime.py:
 * 512 new samples per channel in, 512 samples of voice out, one block (512 samples) late.
 *
 * Two optional controls work on the model's own result (both 0 = the plain model output):
 *   strength  the gain the model chose for each frequency is raised to the power 1 + strength
 *   gaps      turns the output down while the model keeps almost nothing of the input (nobody is speaking)
 * Not thread safe: use one instance per thread.
 */
final class Separator implements AutoCloseable {

    final int n, hop, channels, support, bins, rate;
    private final float[] ana, syn;
    private final String[] stateNames;
    private final OrtEnvironment env = OrtEnvironment.getEnvironment();
    private final OrtSession session;
    private final OnnxTensor specIn, voiceOut;
    private final FloatBuffer specBuf, voiceBuf;
    private final OnnxTensor[][] state;                 // [0 or 1][state]: read from one set, write to the other
    private final FloatBuffer[][] stateBuf;
    private final Map<String, OnnxTensor>[] feeds;
    private final Map<String, OnnxTensor>[] results;
    private int turn;
    private final float[][] inBuf, ola;
    private final float[] re, im, spec, voice, cos, sin;
    private final int[] rev;
    private float gapLevel;

    /** The live picture: power of the sound and of the voice in 28 parts of the hearing range (as in untune-runtime.js). */
    static final int BANDS = 28;
    volatile boolean watch;
    private final double[] bandIn = new double[BANDS], bandVoice = new double[BANDS];
    volatile float[] shownIn, shownVoice;
    private final byte[] bandOf;
    private final boolean[] bandHas = new boolean[BANDS];
    volatile float strength, gaps;

    static byte[] asset(AssetManager am, String path) throws IOException {
        try (InputStream in = am.open(path)) {
            ByteArrayOutputStream out = new ByteArrayOutputStream(Math.max(1 << 16, in.available()));
            byte[] b = new byte[1 << 16];
            for (int k; (k = in.read(b)) > 0; ) out.write(b, 0, k);
            return out.toByteArray();
        }
    }

    @SuppressWarnings("unchecked")
    Separator(AssetManager am, String name, int threads) throws Exception {
        JSONObject m = new JSONObject(new String(asset(am, "public/model/" + name + ".json"), StandardCharsets.UTF_8));
        n = m.getInt("n_fft");
        hop = m.getInt("hop");
        channels = m.getInt("channels");
        support = m.getInt("synthesis_support");
        rate = m.getInt("sr");
        if (channels != 2) throw new IOException("the model is not stereo");
        bins = n / 2 + 1;
        ana = floats(m.getJSONArray("analysis_window"));
        syn = floats(m.getJSONArray("synthesis_tail"));
        JSONArray names = m.getJSONArray("state_inputs"), shapes = m.getJSONArray("state_shapes");
        stateNames = new String[names.length()];
        for (int i = 0; i < stateNames.length; i++) stateNames[i] = names.getString(i);

        try (OrtSession.SessionOptions so = new OrtSession.SessionOptions()) {
            so.setIntraOpNumThreads(threads);
            so.setInterOpNumThreads(1);
            so.addConfigEntry("session.intra_op.allow_spinning", "0");     // sleep between blocks, do not spin (battery)
            so.setOptimizationLevel(OrtSession.SessionOptions.OptLevel.ALL_OPT);
            session = env.createSession(asset(am, "public/model/" + name + ".onnx"), so);
        }
        long[] specShape = {1, bins, channels, 2};
        specBuf = direct(bins * channels * 2);
        voiceBuf = direct(bins * channels * 2);
        specIn = OnnxTensor.createTensor(env, specBuf, specShape);
        voiceOut = OnnxTensor.createTensor(env, voiceBuf, specShape);
        state = new OnnxTensor[2][stateNames.length];
        stateBuf = new FloatBuffer[2][stateNames.length];
        feeds = new Map[2];
        results = new Map[2];
        for (int k = 0; k < 2; k++) {
            for (int i = 0; i < stateNames.length; i++) {
                JSONArray s = shapes.getJSONArray(i);
                long[] shape = new long[s.length()];
                int size = 1;
                for (int j = 0; j < shape.length; j++) size *= (int) (shape[j] = s.getLong(j));
                stateBuf[k][i] = direct(size);
                state[k][i] = OnnxTensor.createTensor(env, stateBuf[k][i], shape);
            }
        }
        for (int k = 0; k < 2; k++) {
            feeds[k] = new HashMap<>();
            results[k] = new HashMap<>();
            feeds[k].put("spec", specIn);
            results[k].put("voice_spec", voiceOut);
            for (int i = 0; i < stateNames.length; i++) {
                feeds[k].put(stateNames[i], state[k][i]);
                results[k].put(stateNames[i] + "_out", state[1 - k][i]);
            }
        }
        bandOf = new byte[bins];
        for (int f = 0; f < bins; f++) {
            double hz = (double) f * rate / n;
            bandOf[f] = (byte) (hz < 60 || hz > 16000 ? -1 : Math.min(BANDS - 1, (int) (BANDS * Math.log(hz / 60) / Math.log(16000 / 60.0))));
            if (bandOf[f] >= 0) bandHas[bandOf[f]] = true;
        }
        inBuf = new float[channels][n - hop];
        ola = new float[channels][support - hop];
        re = new float[n];
        im = new float[n];
        spec = new float[bins * channels * 2];
        voice = new float[bins * channels * 2];
        cos = new float[n / 2];
        sin = new float[n / 2];
        for (int i = 0; i < n / 2; i++) {
            cos[i] = (float) Math.cos(2 * Math.PI * i / n);
            sin[i] = (float) Math.sin(2 * Math.PI * i / n);
        }
        rev = new int[n];
        int bits = Integer.numberOfTrailingZeros(n);
        for (int i = 0; i < n; i++) rev[i] = Integer.reverse(i) >>> (32 - bits);
    }

    private static FloatBuffer direct(int size) {
        return ByteBuffer.allocateDirect(size * 4).order(ByteOrder.nativeOrder()).asFloatBuffer();
    }

    private static float[] floats(JSONArray a) throws org.json.JSONException {
        float[] f = new float[a.length()];
        for (int i = 0; i < f.length; i++) f[i] = (float) a.getDouble(i);
        return f;
    }

    void reset() {
        for (float[] b : inBuf) java.util.Arrays.fill(b, 0f);
        for (float[] b : ola) java.util.Arrays.fill(b, 0f);
        for (FloatBuffer[] set : stateBuf) for (FloatBuffer b : set) for (int i = 0; i < b.capacity(); i++) b.put(i, 0f);
        gapLevel = 0f;
        turn = 0;
    }

    /** x and y: [channel][hop]. y is the voice of the block before x. */
    void process(float[][] x, float[][] y) throws Exception {
        // Both channels go through one FFT: left as the real part, right as the imaginary part.
        int k = n - hop;
        float[] a = inBuf[0], b = inBuf[1];
        for (int i = 0; i < k; i++) {
            re[i] = a[i] * ana[i];
            im[i] = b[i] * ana[i];
        }
        for (int i = 0; i < hop; i++) {
            re[k + i] = x[0][i] * ana[k + i];
            im[k + i] = x[1][i] * ana[k + i];
        }
        for (int c = 0; c < 2; c++) {
            System.arraycopy(inBuf[c], hop, inBuf[c], 0, k - hop);
            System.arraycopy(x[c], 0, inBuf[c], k - hop, hop);
        }
        fft(false);
        for (int f = 0; f < bins; f++) {
            int g = f == 0 ? 0 : n - f, o = f * 4;
            float r = re[f], i = im[f], r2 = re[g], i2 = im[g];
            spec[o] = 0.5f * (r + r2);
            spec[o + 1] = 0.5f * (i - i2);
            spec[o + 2] = 0.5f * (i + i2);
            spec[o + 3] = 0.5f * (r2 - r);
        }
        specBuf.clear();
        specBuf.put(spec);
        session.run(feeds[turn], Collections.<String>emptySet(), results[turn]).close();   // outputs are ours: close() keeps them
        turn = 1 - turn;
        voiceBuf.clear();
        voiceBuf.get(voice);
        controls();
        for (int f = 0; f < bins; f++) {
            int o = f * 4;
            float lr = voice[o], li = voice[o + 1], rr = voice[o + 2], ri = voice[o + 3];
            if (f == 0 || f == n / 2) li = ri = 0f;
            re[f] = lr - ri;
            im[f] = li + rr;
            if (f > 0 && f < n / 2) {
                re[n - f] = lr + ri;
                im[n - f] = rr - li;
            }
        }
        fft(true);
        int base = n - support;
        for (int c = 0; c < 2; c++) {
            float[] tail = ola[c], v = c == 0 ? re : im;
            for (int i = 0; i < hop; i++) y[c][i] = v[base + i] / n * syn[i] + tail[i];
            for (int i = 0; i < support - hop; i++) tail[i] = v[base + hop + i] / n * syn[hop + i];
        }
    }

    private void controls() {
        float s = strength, g = gaps;
        boolean look = watch;
        if (s <= 0f && g <= 0f && !look) return;
        if (look) {
            java.util.Arrays.fill(bandIn, 0);
            java.util.Arrays.fill(bandVoice, 0);
        }
        double in = 1e-9, out = 1e-9;
        for (int f = 0; f < bins; f++) {
            double px = 1e-12, py = 0;
            for (int o = f * channels * 2, e = o + channels * 2; o < e; o++) {
                px += (double) spec[o] * spec[o];
                py += (double) voice[o] * voice[o];
            }
            in += px;
            out += py;
            double kept = py;
            if (s > 0f && py < px) {
                float a = (float) Math.pow(py / px, 0.5 * s);
                for (int o = f * channels * 2, e = o + channels * 2; o < e; o++) voice[o] *= a;
                kept *= a * a;
            }
            int band = bandOf[f];
            if (look && band >= 0) {
                bandIn[band] += px;
                bandVoice[band] += kept;
            }
        }
        float level = g > 0f ? pauses(g, in, out) : 1f;
        if (look) show(level);
    }

    /** Turns the voice down while the model keeps almost nothing. Returns the gain it used. */
    private float pauses(float g, double in, double out) {
        float kept = (float) (10 * Math.log10(out / in));                      // how much of the input the model kept, dB
        gapLevel = kept > gapLevel ? kept : 0.85f * gapLevel + 0.15f * kept;   // opens at once, closes over ~70 ms
        float threshold = -25f + 15f * g;                                      // -25 dB (gentle) to -10 dB (strong)
        float cut = Math.min(24f, Math.max(0f, (threshold - gapLevel) * 2f));
        if (cut > 0f) {
            float a = (float) Math.pow(10, -cut / 20);
            for (int i = 0; i < voice.length; i++) voice[i] *= a;
            return a;
        }
        return 1f;
    }

    private void show(float gain) {
        float[] a = new float[BANDS], v = new float[BANDS];
        for (int b = 0; b < BANDS; b++) {
            int from = bandHas[b] ? b : b > 0 ? b - 1 : 1;         // narrower than one frequency step: as its neighbour
            if (!bandHas[b]) {
                bandIn[b] = bandIn[from];
                bandVoice[b] = bandVoice[from];
            }
            a[b] = (float) bandIn[b];
            v[b] = (float) (bandVoice[b] * gain * gain);
        }
        shownVoice = v;
        shownIn = a;
    }

    private void fft(boolean inverse) {
        for (int i = 0; i < n; i++) {
            int j = rev[i];
            if (j > i) {
                float t = re[i]; re[i] = re[j]; re[j] = t;
                t = im[i]; im[i] = im[j]; im[j] = t;
            }
        }
        float sign = inverse ? 1f : -1f;
        for (int size = 2; size <= n; size <<= 1) {
            int half = size >> 1, step = n / size;
            for (int k = 0; k < half; k++) {
                float wr = cos[k * step], wi = sign * sin[k * step];
                for (int a = k; a < n; a += size) {
                    int b = a + half;
                    float xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - xr;
                    im[b] = im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                }
            }
        }
    }

    @Override
    public void close() throws Exception {
        session.close();
        specIn.close();
        voiceOut.close();
        for (OnnxTensor[] set : state) for (OnnxTensor t : set) t.close();
    }
}
