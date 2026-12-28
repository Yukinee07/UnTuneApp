# UnTune web app

Opens in any modern browser, nothing to install. The Android app shows the same page.

* **Live**: takes the sound of another browser tab (desktop Chrome, Edge) or the microphone, removes the music and plays the voice.
* **A file**: cleans a video or audio file. Play the original and the voice side by side, then save or share it.

Everything runs on the device. After the first visit it also works without internet.

| File | What it does |
|---|---|
| `app.js` | settings, tabs, theme, install |
| `live.js` | Live, in the browser and in the Android app |
| `file.js`, `file-worker.js` | cleaning a file, the player, saving |
| `sw.js` | keeps the app for offline use, receives shared files |
| `.htaccess` | the headers it needs on a server (page isolation, microphone) |

Run it: `node build.mjs web`, then `python web/serve_app.py`. The sound engine, the look and the models are in [`../shared`](../shared).
