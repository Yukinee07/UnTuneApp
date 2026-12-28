#!/bin/bash
# Builds the program and its installer: release/UnTune-Setup.exe and release/UnTune-Windows.zip (the same without an installer)
set -e
cd "$(dirname "$0")"
dotnet build UnTune -c Release -v q -nologo
rm -rf release/UnTune && mkdir -p release/UnTune/models
B=UnTune/bin/Release/net48
cp $B/UnTune.exe $B/UnTune.exe.config $B/*.dll release/UnTune/
rm -f release/UnTune/onnxruntime_providers_shared.dll          # only for graphics cards, which UnTune does not need
cp $B/models/* release/UnTune/models/
# the C++ runtime that onnxruntime.dll needs: not every PC has it
CRT=$(ls -d "/c/Program Files (x86)/Microsoft Visual Studio/"*/*/VC/Redist/MSVC/14.*/x64/Microsoft.VC14*.CRT 2>/dev/null | sort -V | tail -1)
for f in msvcp140 msvcp140_1 vcruntime140 vcruntime140_1; do cp "$CRT/$f.dll" release/UnTune/; done
python - <<'PY'
import os, zipfile
for out, root in (("Setup/payload.zip", "release/UnTune"), ("release/UnTune-Windows.zip", "release")):
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for d, _, files in os.walk("release/UnTune"):
            for f in files: z.write(os.path.join(d, f), os.path.relpath(os.path.join(d, f), root))
PY
dotnet build Setup -c Release -v q -nologo
cp Setup/bin/Release/net48/UnTune-Setup.exe release/
ls -la release
