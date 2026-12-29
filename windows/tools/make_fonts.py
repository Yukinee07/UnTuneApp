# Makes the fonts of the Windows app from the one variable font that all UnTune apps share. Windows (WPF) can not read .woff2 or move its axes.
#   python tools/make_fonts.py [flex.woff2]
import os, sys
from fontTools.ttLib import TTFont, newTable
from fontTools.varLib import instancer

here = os.path.dirname(os.path.abspath(__file__))
source = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "../../shared/fonts/flex.woff2")
out = os.path.join(here, "../UnTune/UI/Fonts")

# file, family, style, weight that Windows sees, axes, tracking in 1/1000 of the size
FONTS = [
    ("UnTuneText-Regular", "UnTune Text", "Regular", 400, dict(wdth=100, wght=450, ROND=0), 0),
    ("UnTuneText-SemiBold", "UnTune Text", "SemiBold", 600, dict(wdth=100, wght=650, ROND=0), 0),
    ("UnTuneText-Bold", "UnTune Text", "Bold", 700, dict(wdth=100, wght=700, ROND=0), 0),
    ("UnTuneDisplay", "UnTune Display", "Regular", 400, dict(wdth=110, wght=780, ROND=100), -22),
]

for file, family, style, weight, axes, tracking in FONTS:
    f = instancer.instantiateVariableFont(TTFont(source), axes, inplace=False)
    f.flavor = None
    f["name"].names = [n for n in f["name"].names if n.nameID in (0, 13, 14)]
    full = family if style == "Regular" else family + " " + style
    names = {1: full, 2: "Regular", 3: "UnTune;" + file, 4: full, 5: "Version 1.0, made from Google Sans Flex 5.0", 6: file, 16: family, 17: style,
             13: "This Font Software is licensed under the SIL Open Font License, Version 1.1.", 14: "https://openfontlicense.org"}
    for i, text in names.items(): f["name"].setName(text, i, 3, 1, 0x409)
    o = f["OS/2"]
    o.usWeightClass, o.usWidthClass, o.achVendID = weight, 5, "UNTN"
    o.fsSelection = (o.fsSelection & ~0b1100001) | 0x40 | 0x80      # neither bold nor italic, and the line height comes from the typo values
    f["head"].macStyle = 0
    o.usWinAscent, o.usWinDescent = f["hhea"].ascent, -f["hhea"].descent
    if tracking:
        step = round(tracking * f["head"].unitsPerEm / 1000)
        for g, (wide, left) in f["hmtx"].metrics.items():
            if wide > -2 * step: f["hmtx"].metrics[g] = (wide + step, left)
    f["gasp"] = newTable("gasp")
    f["gasp"].version, f["gasp"].gaspRange = 1, {0xFFFF: 0x000A}     # smooth edges at every size, no hinting
    for t in ("prep", "fpgm", "cvt ", "STAT", "HVAR", "MVAR", "avar"):
        if t in f: del f[t]
    os.makedirs(out, exist_ok=True)
    f.save(os.path.join(out, file + ".ttf"))
    print(file, os.path.getsize(os.path.join(out, file + ".ttf")) // 1024, "KB")
