using System;

namespace UnTune.Engine;

/// <summary>Mixes voice and original, then low cut, voice clarity, volume and a soft limiter. The same filters as the Android app.</summary>
internal sealed class Tone(int rate)
{
    private float lowCut = -1, clarity = -1, wet = -1, gain = -1;
    private readonly float[] hp = new float[5], pk = new float[5];
    private readonly float[,] hpState = new float[2, 2], pkState = new float[2, 2];

    private static float Step(float[] k, float[,] s, int c, float x)
    {
        float y = k[0] * x + s[c, 0];
        s[c, 0] = k[1] * x - k[3] * y + s[c, 1];
        s[c, 1] = k[2] * x - k[4] * y;
        return y;
    }

    public void Run(float[][] voice, float[][] dry, Settings set, float[] stereo)
    {
        if (set.LowCut != lowCut)
        {
            lowCut = set.LowCut;
            double w = 2 * Math.PI * Math.Max(20, lowCut) / rate, c = Math.Cos(w), a = Math.Sin(w) / 1.4142, a0 = 1 + a;
            hp[0] = hp[2] = (float)((1 + c) / 2 / a0);
            hp[1] = (float)(-(1 + c) / a0);
            hp[3] = (float)(-2 * c / a0);
            hp[4] = (float)((1 - a) / a0);
        }
        if (set.Clarity != clarity)
        {
            clarity = set.Clarity;
            double g = Math.Pow(10, clarity / 40), w = 2 * Math.PI * 3000 / rate, c = Math.Cos(w), a = Math.Sin(w) / 1.6, a0 = 1 + a / g;
            pk[0] = (float)((1 + a * g) / a0);
            pk[1] = pk[3] = (float)(-2 * c / a0);
            pk[2] = (float)((1 - a * g) / a0);
            pk[4] = (float)((1 - a / g) / a0);
        }
        float wetGoal = set.Original ? 0f : set.Removal / 100f, gainGoal = (float)Math.Pow(10, set.Volume / 20.0);
        if (wet < 0) wet = wetGoal;
        if (gain < 0) gain = gainGoal;
        int n = voice[0].Length;
        float dWet = (wetGoal - wet) / n, dGain = (gainGoal - gain) / n;            // slide to a new setting without a click
        bool cut = lowCut > 25 && !set.Original, clear = clarity > 0.05f && !set.Original;
        for (int i = 0; i < n; i++)
        {
            wet += dWet;
            gain += dGain;
            for (int c = 0; c < 2; c++)
            {
                float v = wet * voice[c][i] + (1 - wet) * dry[c][i];
                if (cut) v = Step(hp, hpState, c, v);
                if (clear) v = Step(pk, pkState, c, v);
                v *= gain;
                float a = Math.Abs(v);
                if (a > 0.8f) v = Math.Sign(v) * (0.8f + 0.2f * (float)Math.Tanh((a - 0.8f) / 0.2f));
                stereo[2 * i + c] = v;
            }
        }
        wet = wetGoal;
        gain = gainGoal;
    }
}
