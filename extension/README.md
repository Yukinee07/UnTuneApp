# UnTune for the browser

Removes the music from one tab and keeps the voice. For Chrome, Edge, Brave and other Chromium browsers, version 116 or newer.

## Install
1. Download `UnTune-Extension.zip` from the releases and unzip it.
2. Open `chrome://extensions` (or `edge://extensions`) and turn on **Developer mode**.
3. Choose **Load unpacked** and select the unzipped folder.

Open a video, click the UnTune icon, press Start. `Alt+Shift+U` does the same.

## How it works
`background.js` starts the capture of the tab. The hidden page `offscreen.html` receives the sound and plays the voice.
The model runs in its own worker with a direct line to the browser's audio thread, so a busy page cannot make a gap.
Automatic uses V19 and changes to Light V19, without stopping, when the computer is too busy for it.

The sound engine is in [`../shared`](../shared). `node build.mjs extension` puts everything together in `dist/extension`.
