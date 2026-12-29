<img src="logo/icon_large.png" alt="The UnTune logo: a U whose last piece is knocked out" width="112">

# UnTune

UnTune removes the music from what you watch and keeps the human voice, both speech and singing. It works live and on your own device. Nothing is uploaded.

**[Try it in the browser](https://untune.yusufyunus.com/app/)** or [get the apps](https://untune.yusufyunus.com/).

![The four UnTune apps while they remove music](docs/apps.png)

## The apps

| App | What it cleans | Needs | Code |
|---|---|---|---|
| [Windows program](https://github.com/Yukinee07/UnTuneApp/releases/latest/download/UnTune-Setup.exe) | everything the PC plays | Windows 10 version 2004 or newer | [`windows/`](windows) |
| [Browser extension](https://github.com/Yukinee07/UnTuneApp/releases/latest/download/UnTune-Extension.zip) | the sound of one tab | Chrome, Edge or Brave 116 or newer | [`extension/`](extension) |
| [Android app](https://github.com/Yukinee07/UnTuneApp/releases/latest/download/UnTune-Android.apk) | other apps, and saved files | Android 10 for live, 7 for files | [`android/`](android) |
| [Web app](https://untune.yusufyunus.com/app/) | a shared tab, the microphone or a saved file | a current browser | [`web/`](web) |

Some programs do not share their sound. Spotify and Netflix on Android are two of them, and so are Windows programs that take the sound card for themselves.

## What it does to the sound

![Spectrograms: speech with music, the output of UnTune, and the voice as it was recorded](docs/before-after.jpg)

Green is the voice, gold is the music. The clip is 14 seconds long. UnTune hears it once, as it plays.

## The model

V19 is a causal band-split network that we trained ourselves on one laptop GPU. It works on blocks of 11.6 ms and has a delay of 23.2 ms. Light V19 is the small version for slower computers and phones.

![The V19 network](docs/network.png)

| | V19 | Light V19 |
|---|---|---|
| Parameters | 9.96 million | 1.72 million |
| File in the apps (8-bit) | 10.3 MB | 2.3 MB |
| Songs, SDR (50 MUSDB18-HQ test songs, mean) | 5.34 dB | 4.26 dB |
| Speech over music, SDR (75 clips, mean) | 15.49 dB | 14.08 dB |
| Music left in the pauses of speech | -40.2 dB | -38.9 dB |

The scores are from the full-precision models. What still gets through: music that sounds at the same moment and in the same range as the voice.

## Folders

| Folder | What is in it |
|---|---|
| [`shared/`](shared) | the sound engine, the look and both models, used by the extension, the web app and the Android app |
| [`windows/`](windows), [`extension/`](extension), [`web/`](web), [`android/`](android) | the four apps |
| [`site/`](site) | the page at [untune.yusufyunus.com](https://untune.yusufyunus.com/) |
| [`logo/`](logo) | the logo and the scripts that draw it |
| [`archive/fyp1/`](archive/fyp1) | the first version of the project (June 2026), a web app built on HS-TasNet |

`node build.mjs` puts the extension and the web app together in `dist/`. Each app has its own README with the build steps.

## Who made it

A final year project at the International Islamic University Malaysia (IIUM) by **Yusuf Yunus** and **Suhaib Adnaan**, supervised by Asst. Prof. Dr. Sharyar Wani.

The models were trained on MUSDB18-HQ, VCTK, EARS and FMA. Parts of this data allow only non-commercial use, so please use the models for study and personal use only. The apps contain [ONNX Runtime](https://onnxruntime.ai) (MIT License) and the page contains [three.js](https://threejs.org) (MIT License). The letters are [Google Sans Flex](https://fonts.google.com/specimen/Google+Sans+Flex) (SIL Open Font License, [`shared/fonts/`](shared/fonts)).
