"""Puts the logo into all apps: python logo/make_icons.py  (needs Pillow; run render.mjs first if the logo changed)

96 pixels and more use the rendered logo, smaller sizes the flat one, which stays clear."""
import pathlib
from PIL import Image, ImageDraw

HERE = pathlib.Path(__file__).resolve().parent
ROOT, RES = HERE.parent, HERE.parent / "android/android/app/src/main/res"
GROUND, LARGE = (12, 74, 58, 255), 96
icon, mark, flat = (Image.open(HERE / f"{n}_large.png").convert("RGBA") for n in ("icon", "mark", "flat"))


def at(size):
    return (icon if size >= LARGE else flat).resize((size, size), Image.LANCZOS)


def on_ground(w, h, part, ground=GROUND):
    """The mark alone in the middle of a full ground: part is its share of the shorter side."""
    out, n = Image.new("RGBA", (w, h), ground), round(min(w, h) * part)
    out.alpha_composite(mark.resize((n, n), Image.LANCZOS), ((w - n) // 2, (h - n) // 2))
    return out


def save(im, path):
    path.parent.mkdir(parents=True, exist_ok=True)
    im.save(path, optimize=True)


for app, sizes in {"web": (16, 32, 48, 128, 192, 512), "extension": (16, 32, 48, 128)}.items():
    for n in sizes:
        save(at(n), ROOT / app / "icons" / f"icon{n}.png")
save(on_ground(512, 512, 0.66), ROOT / "web/icons/maskable512.png")          # phones cut their own shape out of this one

save(at(128), ROOT / "windows/UnTune/Assets/icon128.png")
sizes = (16, 20, 24, 32, 40, 48, 64, 128, 256)
at(256).save(ROOT / "windows/UnTune/Assets/untune.ico", sizes=[(n, n) for n in sizes], append_images=[at(n) for n in sizes[:-1]])

for name, k in {"mdpi": 1, "hdpi": 1.5, "xhdpi": 2, "xxhdpi": 3, "xxxhdpi": 4}.items():
    d, n, big = RES / f"mipmap-{name}", round(48 * k), round(108 * k)
    save(at(n), d / "ic_launcher.png")
    mask = Image.new("L", (n * 4, n * 4), 0)
    ImageDraw.Draw(mask).ellipse((0, 0, n * 4 - 1, n * 4 - 1), fill=255)
    disc = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    disc.paste(on_ground(n, n, 0.72), (0, 0), mask.resize((n, n), Image.LANCZOS))
    save(disc, d / "ic_launcher_round.png")
    save(on_ground(big, big, 0.5, (0, 0, 0, 0)), d / "ic_launcher_foreground.png")      # 108 dp, the outer third may be cut off
for p in RES.glob("drawable*/splash.png"):
    save(on_ground(*Image.open(p).size, 0.34).convert("RGB"), p)
(RES / "values/ic_launcher_background.xml").write_text('<?xml version="1.0" encoding="utf-8"?>\n<resources>\n    <color name="ic_launcher_background">#0C4A3A</color>\n</resources>\n', encoding="utf-8")
print("icons written")
