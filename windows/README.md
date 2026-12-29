# UnTune for Windows

Press Start and play anything. You hear the voices without the music. No virtual cable, no driver, no restart.

**Needs** Windows 10 version 2004 (May 2020) or newer, 64-bit.

## How it works
1. Windows gives UnTune a copy of what the other programs play (process loopback capture).
2. V19 takes the music out, 11.6 ms at a time, on one processor core.
3. UnTune plays the voice on your speakers or headphones. The originals are kept 60 dB down, so you do not hear them.

The originals are turned down with the *balance* Windows keeps for each program, not with the volume, so the volume mixer works as usual.
Stop puts every balance back. If UnTune crashes, a small guard process does it. If the power goes out, it happens at the next sign-in.

The delay adjusts itself: it starts at about 60 ms, grows a little after a gap, comes down again when all is well, and is remembered for each device.

## Limits
- Programs that take the sound card for themselves (exclusive mode) cannot be captured. Turn that option off in the program.
- Protected films may not share their sound. UnTune notices this and lets them play as they are.

## Build
`bash build.sh` with the .NET SDK. The result is `release/UnTune-Setup.exe`.

`tests/Bench` checks the engine through a silent virtual cable: match with the reference model, speed, gaps under load, a crash while live, and the switch for each program.
`tests/Shots` takes pictures of the real window outside the screen, presses every control while a file plays, and measures what the window costs.

The look follows `shared/theme.css`. `tools/make_fonts.py` makes the four font files in `UnTune/UI/Fonts` from `shared/fonts/flex.woff2`.
