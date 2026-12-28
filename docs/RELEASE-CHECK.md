# Release checks

Everything in `tools/verify.sh` runs on a simulated Spectrum. These are the checks that need a real machine.
Fill in the results and keep them with the release.
Each merge into `main` publishes a release with the packages for sections 1 and 2, so check those files soon after.
If one is no good, edit the release and tick "Set as a pre-release", so that it stops being the latest. The fix gets the next version.

## 1. A clean Windows PC

Make the package with `tools/package-windows.sh sjasmplus-1.24.1.win.zip`, or run the "Windows package" workflow on GitHub,
which also tries the result on a second machine and saves a screenshot. Then, on a PC without the .NET SDK or sjasmplus:

| Check | Expect | Result |
|---|---|---|
| Unzip it and run `SpectrumStudio.exe` | Windows warns that it is unsigned, then the editor opens | |
| Open `samples\test-room.json` and look at every tab | Four levels, eight sprites, music that plays | |
| Paint a tile, undo it, then Save as | The file opens again | |
| Build | `game.tap` appears in `samples\build`, with no errors in the log | |
| Choose an emulator, then Build and run | The game starts in it | |

## 2. A clean Mac

Make the package with `tools/package-macos.sh`, or run the "macOS package" workflow on GitHub.
Then, on a Mac without the .NET SDK or sjasmplus:

| Check | Expect | Result |
|---|---|---|
| Unzip it and open `Spectrum Studio.app` | Allow it in Privacy & Security (or `xattr -dr com.apple.quarantine`), then the editor opens | |
| Open `samples/test-room.json` (`⌘O`) and look at every tab | Four levels, eight sprites, music that plays | |
| Paint a tile, undo it (`⌘Z`), then Save as | The file opens again | |
| Build | `game.tap` appears in `samples/build`, with no errors in the log | |
| Choose an emulator `.app`, then Build and run | The game starts in it | |

## 3. An emulator

The simulator used here models the 48K and the 128K. Try both in an ordinary emulator before using hardware.

| Check | 48K | 128K |
|---|---|---|
| `game.tap` loads and reaches the title screen, with its tune | | |
| No tearing or flicker while walking both ways through level 1 | | |
| Level 2 loads after level 1 | Asks for the tape | No tape needed |
| With a picture imported on the Title tab: it shows while loading and on the title screen | | |
| The same picture after a game over | Shows if the Title tab says it fits | Shows |
| The boss can be beaten, and the game says YOU HAVE WON | | |
| The high scores take turns with the title screen, and a good score asks for initials | | |
| A Kempston joystick plays the game, starts it and enters initials | | |
| So does a Sinclair joystick, in each socket | | |
| With no joystick, nothing moves on its own | | |

## 4. A real Spectrum

Any of these will load it:

- **A phone or computer and a cable.** Play `game.wav` into the EAR socket. Use a mono lead or one channel, turn off
  sound effects and equalisers, and start at about three quarters of full volume. Do not convert it to MP3.
- **A tape-loading device** such as a TZXDuino: use `game.tzx`.
- **A DivMMC or similar**: use `game.tap`, or `game128.sna` on a 128K. A device that replaces the ROM's tape loader
  has to handle blocks without headers, which the levels are.

On a 48K type `LOAD ""` (J, then Symbol Shift and P twice) and Enter. On a 128K, choose Tape Loader.

| Check | 48K | 128K, +2 | +2A, +3 |
|---|---|---|---|
| Model and issue | | | |
| Loads and reaches the title screen | | | |
| Sound: title tune, effects, music during play (128K) | | | |
| Five minutes of level 1 with no tearing at the top or bottom of a sprite | | | |
| Next level: a 48K says when to play the tape. Stop it when the level appears | | | |
| Stopping the tape halfway through a level, then rewinding, recovers | | | |
| The boss, a win and a game over | | | |

**The +2A and +3 are not supported yet.** Their screen timing and memory contention differ from the 128K the engine is tuned for,
so expect tearing. Note what happens, but it is not a fault in the build.

If it tears on a 48K or 128K, note the model, where on the screen, and what was moving.
The beam timing is set by `BEAM_WAIT` and `COLOUR_DELAY` in `engine/main.asm`. Clones such as the Pentagon also differ.
