"""What V19 does inside while it cleans the sample of the page: how/run.txt, for the machine on the page "Inside UnTune".

    python tools/make_run.py probe.npz      (probe.npz: a recording of the model, one row for each block of 11.6 ms)

Text (base64), one byte per number, because download managers grab files that look like data.
  head     Uint16: frames, moments, blocks per frame, blocks in all
  frames   every third block:  whole sound, voice, opening of the filter, loudness, memory, comparison   (6 x 41 groups)
  moments  single blocks for slow motion: block number (2 bytes), wave in 48, wave out 48, spectrum 96,
           then 41 groups each: whole sound, voice, opening, loudness, and memory and comparison of the six layers"""
import base64, pathlib, sys
import numpy as np

HERE = pathlib.Path(__file__).resolve().parent.parent / "how"
z = np.load(sys.argv[1]); EVERY, MOMENTS = 3, 32
T = z["BP"].shape[0]
db = lambda x: 10 * np.log10(x + 1e-9)
top = np.percentile(db(z["BP"]), 99.6)
loud = lambda x: np.clip((db(x) - top + 58) / 58, 0, 1)
unit = lambda a: np.clip((a - np.percentile(a, 8)) / (np.percentile(a, 99) - np.percentile(a, 8)), 0, 1)
mix = loud(z["BP"]); voice = np.minimum(mix, loud(z["BV"]))
opening = np.clip(z["M"][:, :, 0], 0, 1); level = np.clip((z["level"] * 20 + 50) / 70, 0, 1)
memory, compare = np.stack([unit(a) for a in z["time"]]), np.stack([unit(a) for a in z["band"]])
byte = lambda a: (np.clip(a, 0, 1) * 255).round().astype(np.uint8)
frames = np.stack([mix, voice, opening, level, memory[5], compare[5]], 1)[::EVERY]

hz = np.arange(1025) * 44100 / 2048; cut = np.geomspace(60, 16000, 97)
def spectrum(t):
    out = []
    for a, b in zip(cut, cut[1:]):
        m = (hz >= a) & (hz < b)
        out.append(z["P"][t, m].mean() if m.any() else np.interp((a * b) ** 0.5, hz, z["P"][t]))
    return loud(np.array(out))
def wave(x, t, peak):
    s = x.mean(0)[t * 512:(t + 1) * 512][:480].reshape(48, 10); i = np.abs(s).argmax(1)
    return s[np.arange(48), i] / peak * 0.5 + 0.5
# one moment in each stretch of the sample: the block where voice and music are both strong. Every fourth one is a pause of the voice
rows, size = [], (T - 90) // MOMENTS
for k in range(MOMENTS):
    r = np.arange(60 + k * size, 60 + (k + 1) * size); v, m = voice[r].mean(1), (mix - voice)[r].mean(1)
    t = int(r[np.argmin(v - m)] if k % 4 == 3 else r[np.argmax(np.minimum(v, .4) + m)])
    peak = max(np.abs(z["mix"].mean(0)[t * 512:(t + 1) * 512]).max(), 0.05)
    a = [np.array([t & 255, t >> 8], np.uint8), byte(wave(z["mix"], t, peak)), byte(wave(z["out"], t, peak)), byte(spectrum(t))]
    a += [byte(q[t]) for q in (mix, voice, opening, level)] + [byte(memory[:, t]).ravel(), byte(compare[:, t]).ravel()]
    rows.append(np.concatenate(a))
raw = np.array([len(frames), MOMENTS, EVERY, T], "<u2").tobytes() + byte(frames).tobytes() + np.stack(rows).tobytes()
(HERE / "run.txt").write_text(base64.b64encode(raw).decode())
print("frames", len(frames), "moment", len(rows[0]), "bytes", len(raw), "text", (HERE / "run.txt").stat().st_size)
