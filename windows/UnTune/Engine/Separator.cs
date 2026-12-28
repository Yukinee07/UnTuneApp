using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;

namespace UnTune.Engine;

/// <summary>
/// The V19 model as a stream: 512 new samples per channel in, 512 samples of voice out, one block (11.6 ms) late.
/// The same steps as untune-runtime.js and Separator.java. Nothing is allocated while it runs.
/// </summary>
internal sealed class Separator : IDisposable
{
    public const int Rate = 44100, Hop = 512, Bands = 28;
    private const int N = 2048, Support = 1024, Bins = N / 2 + 1;
    private static readonly RunOptions Run = new();

    private readonly InferenceSession session;
    private readonly OrtIoBinding[] binding = new OrtIoBinding[2];          // read from one set of states, write to the other
    private readonly List<OrtValue> values = [];
    private readonly List<float[]> states = [];
    private readonly float[] spec = new float[Bins * 4], voice = new float[Bins * 4];
    private readonly float[] analysis, synthesis;
    private readonly float[][] past = [new float[N - Hop], new float[N - Hop]], tail = [new float[Support - Hop], new float[Support - Hop]];
    private readonly float[] re = new float[N], im = new float[N], cos = new float[N / 2], sin = new float[N / 2];
    private readonly int[] rev = new int[N], bandOf = new int[Bins];
    private int turn;
    private float gapLevel;

    /// <summary>0 = the model's own result. Raises the gain the model chose for each frequency to the power 1 + strength.</summary>
    public float Strength;
    /// <summary>0 = off. Turns the output down while the model keeps almost nothing (nobody is speaking).</summary>
    public float Gaps;
    /// <summary>Power of the sound and of the voice in it, per band, for the picture in the window.</summary>
    public readonly float[] BandIn = new float[Bands], BandVoice = new float[Bands];
    public string Name { get; }

    public Separator(string folder, string name, int threads)
    {
        Name = name;
        string about = File.ReadAllText(Path.Combine(folder, name + ".json"));
        analysis = Numbers(about, "analysis_window");
        synthesis = Numbers(about, "synthesis_tail");
        if (analysis.Length != N || synthesis.Length != Support) throw new InvalidDataException("The model file is damaged. Please install UnTune again.");

        OrtEnv.Instance().DisableTelemetryEvents();                         // UnTune sends nothing anywhere
        using var o = new SessionOptions
        {
            IntraOpNumThreads = threads, InterOpNumThreads = 1, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
        };
        o.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");    // sleep between blocks
        o.AddSessionConfigEntry("session.set_denormal_as_zero", "1");
        session = new InferenceSession(Path.Combine(folder, name + ".onnx"), o);

        OrtValue specIn = Tensor(spec, [1, Bins, 2, 2]), voiceOut = Tensor(voice, [1, Bins, 2, 2]);
        for (int k = 0; k < 2; k++)
        {
            binding[k] = session.CreateIoBinding();
            binding[k].BindInput("spec", specIn);
            binding[k].BindOutput("voice_spec", voiceOut);
        }
        foreach (KeyValuePair<string, NodeMetadata> s in session.InputMetadata)
        {
            if (s.Key == "spec") continue;
            long[] shape = Array.ConvertAll(s.Value.Dimensions, d => (long)d);
            long size = 1;
            foreach (long d in shape) size *= d;
            OrtValue[] pair = new OrtValue[2];
            for (int k = 0; k < 2; k++)
            {
                var data = new float[size];
                states.Add(data);
                pair[k] = Tensor(data, shape);
            }
            for (int k = 0; k < 2; k++)
            {
                binding[k].BindInput(s.Key, pair[k]);
                binding[k].BindOutput(s.Key + "_out", pair[1 - k]);
            }
        }

        for (int i = 0; i < N / 2; i++)
        {
            cos[i] = (float)Math.Cos(2 * Math.PI * i / N);
            sin[i] = (float)Math.Sin(2 * Math.PI * i / N);
        }
        for (int i = 0, bits = 11; i < N; i++)
            for (int b = 0; b < bits; b++) rev[i] |= ((i >> b) & 1) << (bits - 1 - b);
        for (int f = 0; f < Bins; f++)                                      // 60 Hz to 16 kHz, evenly spaced to the ear
        {
            double hz = f * (double)Rate / N;
            bandOf[f] = hz < 60 || hz > 16000 ? -1 : Math.Min(Bands - 1, (int)(Bands * Math.Log(hz / 60) / Math.Log(16000.0 / 60)));
        }
        // at the low end some bands are narrower than one frequency step: they show their neighbour
        for (int b = 0; b < Bands; b++) if (Array.IndexOf(bandOf, b) < 0) empty.Add(b);
    }

    private readonly List<int> empty = [];

    private OrtValue Tensor(float[] data, long[] shape)
    {
        OrtValue v = OrtValue.CreateTensorValueFromMemory(data, shape);
        values.Add(v);
        return v;
    }

    private static float[] Numbers(string json, string key)
    {
        Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\\[([^\\]]*)\\]");
        if (!m.Success) return [];
        return Array.ConvertAll(m.Groups[1].Value.Split(','), s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Reset()
    {
        foreach (float[] s in states) Array.Clear(s, 0, s.Length);
        for (int c = 0; c < 2; c++)
        {
            Array.Clear(past[c], 0, past[c].Length);
            Array.Clear(tail[c], 0, tail[c].Length);
        }
        gapLevel = 0;
        turn = 0;
    }

    /// <summary>x and y: left and right, 512 samples each. y is the voice of the block before x.</summary>
    public void Process(float[][] x, float[][] y)
    {
        const int keep = N - Hop;
        // left goes in as the real part and right as the imaginary part: one transform does both
        for (int i = 0; i < keep; i++)
        {
            re[i] = past[0][i] * analysis[i];
            im[i] = past[1][i] * analysis[i];
        }
        for (int i = 0; i < Hop; i++)
        {
            re[keep + i] = x[0][i] * analysis[keep + i];
            im[keep + i] = x[1][i] * analysis[keep + i];
        }
        for (int c = 0; c < 2; c++)
        {
            Array.Copy(past[c], Hop, past[c], 0, keep - Hop);
            Array.Copy(x[c], 0, past[c], keep - Hop, Hop);
        }
        Transform(-1);
        for (int f = 0; f < Bins; f++)
        {
            int g = (N - f) & (N - 1), o = f * 4;
            spec[o] = 0.5f * (re[f] + re[g]);
            spec[o + 1] = 0.5f * (im[f] - im[g]);
            spec[o + 2] = 0.5f * (im[f] + im[g]);
            spec[o + 3] = 0.5f * (re[g] - re[f]);
        }
        session.RunWithBinding(Run, binding[turn]);
        turn = 1 - turn;
        Controls();

        re[0] = voice[0];
        im[0] = voice[2];
        re[N / 2] = voice[N * 2];
        im[N / 2] = voice[N * 2 + 2];
        for (int f = 1; f < N / 2; f++)
        {
            int o = f * 4;
            float lr = voice[o], li = voice[o + 1], rr = voice[o + 2], ri = voice[o + 3];
            re[f] = lr - ri;
            im[f] = li + rr;
            re[N - f] = lr + ri;
            im[N - f] = rr - li;
        }
        Transform(1);
        for (int i = 0; i < Hop; i++)
        {
            y[0][i] = re[N - Support + i] / N * synthesis[i] + tail[0][i];
            y[1][i] = im[N - Support + i] / N * synthesis[i] + tail[1][i];
            tail[0][i] = re[N - Hop + i] / N * synthesis[Hop + i];
            tail[1][i] = im[N - Hop + i] / N * synthesis[Hop + i];
        }
    }

    private void Controls()
    {
        double all = 1e-9, kept = 1e-9;
        Array.Clear(BandIn, 0, Bands);
        Array.Clear(BandVoice, 0, Bands);
        for (int f = 0, o = 0; f < Bins; f++, o += 4)
        {
            float px = spec[o] * spec[o] + spec[o + 1] * spec[o + 1] + spec[o + 2] * spec[o + 2] + spec[o + 3] * spec[o + 3] + 1e-12f;
            float py = voice[o] * voice[o] + voice[o + 1] * voice[o + 1] + voice[o + 2] * voice[o + 2] + voice[o + 3] * voice[o + 3];
            all += px;
            kept += py;
            if (Strength > 0 && py < px)
            {
                float a = (float)Math.Pow(py / px, 0.5 * Strength);
                voice[o] *= a;
                voice[o + 1] *= a;
                voice[o + 2] *= a;
                voice[o + 3] *= a;
                py *= a * a;
            }
            int b = bandOf[f];
            if (b < 0) continue;
            BandIn[b] += px;
            BandVoice[b] += py;
        }
        foreach (int b in empty)
        {
            int from = b > 0 ? b - 1 : b + 1;
            BandIn[b] = BandIn[from];
            BandVoice[b] = BandVoice[from];
        }
        if (Gaps <= 0) return;
        float share = (float)(10 * Math.Log10(kept / all));                     // how much of the sound the model kept, dB
        gapLevel = share > gapLevel ? share : 0.85f * gapLevel + 0.15f * share; // opens at once, closes over about 70 ms
        float cut = Math.Min(24f, Math.Max(0f, (-25f + 15f * Gaps - gapLevel) * 2f));
        if (cut <= 0) return;
        float quiet = (float)Math.Pow(10, -cut / 20);
        for (int i = 0; i < voice.Length; i++) voice[i] *= quiet;
        for (int b = 0; b < Bands; b++) BandVoice[b] *= quiet * quiet;
    }

    private unsafe void Transform(int direction)
    {
        fixed (float* r = re, m = im, c = cos, s = sin)
        {
            for (int i = 0; i < N; i++)
            {
                int j = rev[i];
                if (j <= i) continue;
                (r[i], r[j]) = (r[j], r[i]);
                (m[i], m[j]) = (m[j], m[i]);
            }
            for (int size = 2; size <= N; size <<= 1)
            {
                int half = size >> 1, step = N / size;
                for (int k = 0; k < half; k++)
                {
                    float wr = c[k * step], wi = direction * s[k * step];
                    for (int a = k; a < N; a += size)
                    {
                        int b = a + half;
                        float xr = r[b] * wr - m[b] * wi, xi = r[b] * wi + m[b] * wr;
                        r[b] = r[a] - xr;
                        m[b] = m[a] - xi;
                        r[a] += xr;
                        m[a] += xi;
                    }
                }
            }
        }
    }

    public void Dispose()
    {
        foreach (OrtIoBinding b in binding) b.Dispose();
        foreach (OrtValue v in values) v.Dispose();
        session.Dispose();
    }
}
