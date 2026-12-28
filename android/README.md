# UnTune for Android

Removes the music from what other apps play, live, and cleans saved files. Android 10 or newer for Live, Android 7 for files.

## The screen question

Android has no separate permission for "hear other apps". It only offers it together with screen recording, so it shows
"Share your screen?" even though UnTune never takes the picture. UnTune keeps that question out of the way:

* **Once is enough.** Stop only pauses: nothing is captured and the volumes go back, but the permission stays. Start
  goes on in about a second without a question, from the app, the notification or the quick settings tile.
  Android asks again after "Turn off completely" or a restart of the phone.
* **Never again, if you like.** Connect the phone to a Windows PC once and open
  [`setup/UnTune-Phone-Setup.bat`](setup/UnTune-Phone-Setup.bat). It allows this one permission for this one app
  (`appops set my.iium.untune PROJECT_MEDIA allow`). Run it with the word `undo` to take it back.

## How it works

`LiveService` captures the sound of other apps (`AudioPlaybackCapture`), mutes the original through the media volume,
runs V19 with ONNX Runtime and plays the voice on the alarm stream. The volume keys change the voice.

* **Model:** the phone is timed at the start. V19 where it fits, Light V19 where it does not.
* **Delay:** starts at 100 ms of reserve, grows only when the phone makes a gap and shrinks again when all is calm.
* **Apps that say no:** Spotify, Netflix and some others do not let any app hear them. UnTune says so and leaves them alone.

The pages come from [`web/`](../web), the same ones as the web app.

## Build

```
npm install
bash tools/build_live.sh        # UnTune-Android.apk for phones
bash tools/build_live.sh emu    # debug and release builds for the emulator, with a small test player
```
