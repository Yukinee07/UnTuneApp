#!/usr/bin/env bash
# Builds UnTune for Android. The page is web/, the look and the models are in shared/.   bash android/tools/build_live.sh [emu]
#   no argument: phones (arm64 and 32-bit arm) -> UnTune-Android.apk      emu: the PC emulator (x86_64), for tests
set -euo pipefail
source /d/00.FYP/Android/env.sh
cd "$(dirname "$0")/.."
node ../build.mjs android
rm -rf www/sw.js www/.htaccess www/README.md www/serve_app.py www/lib/ort-wasm-simd-threaded.wasm.map
APPDATA='D:\00.FYP\Android\appdata' npx cap copy android >/dev/null
cd android
if [ "${1:-}" = emu ]; then ./gradlew.bat :app:assembleDebug :app:assembleRelease :testplayer:assembleDebug -Pemu --no-daemon -q; exit; fi
./gradlew.bat :app:assembleRelease --no-daemon -q
cp app/build/outputs/apk/release/app-release.apk ../UnTune-Android.apk
ls -la ../UnTune-Android.apk
