"""The sample of the page as a small height map for the 3D scene: demo/sound.txt.

    python tools/make_sound.py          (needs ffmpeg and numpy)

200 rows in time, 28 bands from low to high. Two bytes each: height of the whole sound, height of the voice in it.
Written as text (base64), because download managers grab files that look like data.
The bands and the scale are those of shared/untune-bars.js."""
import base64, pathlib, subprocess
import numpy as np

HERE = pathlib.Path(__file__).resolve().parent.parent / "demo"
RATE, SIZE, ROWS, BANDS, LOW, HIGH = 44100, 4096, 200, 28, 60.0, 16000.0


def load(name):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(HERE / name), "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"], capture_output=True, check=True).stdout
    return np.frombuffer(raw, np.float32)


def bands(x):
    hop, w = len(x) / ROWS, np.hanning(SIZE)
    x = np.concatenate([x[-SIZE:], x, x[:SIZE]])                 # the sample repeats
    hz = np.fft.rfftfreq(SIZE, 1 / RATE)
    which = np.floor(BANDS * np.log(np.maximum(hz, 1) / LOW) / np.log(HIGH / LOW)).astype(int)
    out = np.zeros((ROWS, BANDS))
    for r in range(ROWS):
        at = int(SIZE + r * hop - SIZE / 2)
        p = np.abs(np.fft.rfft(x[at:at + SIZE] * w)) ** 2
        for b in range(BANDS):
            m = which == b
            out[r, b] = p[m].mean() if m.any() else -1
    for b in range(BANDS):
        if (out[:, b] < 0).all():
            out[:, b] = out[:, b + 1] if b == 0 else out[:, b - 1]
    return 10 * np.log10(out + 1e-9) + 0.9 * np.arange(BANDS)


mix, voice = bands(load("mix.snd")), bands(load("voice.snd"))
top = np.percentile(mix, 99.7)
high = np.clip((mix - top + 46) / 46, 0, 1) ** 1.25
low = np.minimum(high, np.clip((voice - top + 46) / 46, 0, 1) ** 1.25)
(HERE / "sound.txt").write_text(base64.b64encode((np.stack([high, low], -1) * 255).round().astype(np.uint8).tobytes()).decode())
print("rows", ROWS, "mean height", high.mean().round(3), "voice", low.mean().round(3), "music on top", (high - low).mean().round(3))
