# Spectrum Studio

A tile and level editor that builds side-scrolling games for the ZX Spectrum 48K and 128K.
So far: tile, map, sprite, animation and sound editors, a full-screen title picture, and an engine that scrolls 2 pixels at 25 fps
with a player, a weapon and three enemies on screen. The player walks, jumps, crouches, climbs and
fights through up to 16 levels made in the studio, with hazards, pickups, health, lives, bosses
and a high score table.
A 128K has music and effects on its sound chip. A 48K has beeper effects and a title tune.

![The demo's first level being played](docs/images/playing.gif)

| The Deep Caves | The Castle | The Horned King |
|---|---|---|
| ![A cave with a ladder, treasure and a bat](docs/images/caves.png) | ![A castle with skeletons, spikes and a potion](docs/images/castle.png) | ![The player jumping over a skull thrown by the boss](docs/images/boss.png) |

These are the demo game's own frames, from a simulated 128K. This is the studio that made it:

![The Level tab, with tiles, blocks and the map](docs/images/studio-level.png)

| Sprites | Sound |
|---|---|
| ![The Sprites tab, with a frame, its body box and an animation](docs/images/studio-sprites.png) | ![The Sound tab, with music and the shape of an effect](docs/images/studio-sound.png) |

| Folder | Contents |
|---|---|
| `src/Studio.App` | Avalonia editor |
| `src/Studio.Core` | Project model, level compiler, build pipeline |
| `src/Studio.Cli` | `studio new`, `studio build`, `studio tune` and `studio picture` |
| `samples/music` | The demo's tunes, made by `tools/make_demo_music.py` |
| `engine` | Z80 engine (sjasmplus syntax) |
| `tools` | Checks against a simulated Spectrum, and the Windows and macOS packaging |
| `docs/images` | The pictures on this page |
| `docs/RELEASE-CHECK.md` | What to check on a real PC, Mac and Spectrum |

## Set up (macOS)

    brew install dotnet@10
    tools/get-sjasmplus.sh      # downloads and builds the assembler

To work on it in Windows, install the .NET 10 SDK and put `sjasmplus.exe` on PATH or beside the app.
`SPECTRUM_STUDIO_SJASMPLUS` can point to it anywhere else.

## Windows and macOS packages

`tools/package-windows.sh sjasmplus-1.24.1.win.zip` makes `dist/SpectrumStudio`, a folder that needs nothing else installed.
The zip is the [official one](https://github.com/z00m128/sjasmplus/releases/tag/v1.24.1), and the script checks it is unchanged.
`tools/package-macos.sh` (run on a Mac, or given `osx-arm64` / `osx-x64`) builds `sjasmplus` and makes `dist/SpectrumStudio` with `Spectrum Studio.app`.
The "Windows package" and "macOS package" workflows on GitHub do the same, then try each result on a second machine.
`SpectrumStudio.exe --build PROJECT.json FOLDER` (or `"Spectrum Studio.app/Contents/MacOS/SpectrumStudio" --build PROJECT.json FOLDER`) builds a game without opening the window, and writes `build.log` there.

Each pull request merged into `main` gets the next version: 0.8.1 after 0.8.0. The "Release" workflow tags it, builds the apps
for Windows, Apple silicon and Intel Macs, tries each one, and publishes them on the Releases page. If anything fails, nothing
is published. Nobody has tried them by hand at that point, so go through [the release checks](docs/RELEASE-CHECK.md) afterwards.
For a bigger step, push the tag yourself: `git tag v0.9 && git push origin v0.9`. Later merges carry on from there.
A tag such as `v0.9-beta1` makes a pre-release, and the next merge after it is 0.9.0.

The app's icon is drawn by `tools/make_icon.py`. Change the picture there and run it to remake `icon.ico` and `AppIcon.icns`.

## Use

    . ./env.sh
    dotnet run --project src/Studio.App -- samples/test-room.json   # editor
    dotnet test tests/Studio.Tests                                  # unit and editor tests
    tools/verify.sh                                                 # engine on a simulated 48K and 128K

SPACE starts the game from the title screen. O and P walk, Q jumps and climbs up, A crouches and climbs down, and SPACE slashes.
Hold Q while falling to grab a ladder or rope. On a swinging rope, press Q again to jump off or A to let go.

Joysticks work at the same time as the keys, with nothing to choose: Kempston, and Sinclair in either socket of an
Interface 2 or on a +2. Up jumps, and fire slashes and starts the game. Sinclair joysticks press the number keys, so those work too.

`tools/verify.sh` also needs SkoolKit: `python3 -m venv .toolchain/py && .toolchain/py/bin/pip install -r tools/requirements.txt`

GitHub runs both sets of checks for every pull request, and again when it is merged.

## Building a game

**Build** makes these in a `build` folder beside the project:

| File | For |
|---|---|
| `game.tap`, `game.tzx` | The whole game, for either machine |
| `game.wav` | The sound of the tape, to play into a real Spectrum |
| `game128.sna` | The whole game on a 128K, ready to start |
| `game.sna` | A 48K with the first level loaded. Insert `game.tap` for the rest |

**Test this level** (F6) builds a game that starts at the level you are editing, in `build/test`.
From the command line: `studio build PROJECT.json [FOLDER] [FIRST LEVEL]`.

- **A 128K** reads the whole tape at the start and keeps the levels, music and title picture in its spare memory: 81,920 bytes, packed,
  of which 32,768 can hold music. After that it never needs the tape. The Memory tab shows how much is used.
- **A 48K** loads one level at a time, and says when to play the tape. Starting again after a later level means rewinding,
  and the game says that too. `game.tzx` stops the tape after each level on a 48K. With `game.tap`, stop it yourself,
  or let the emulator do it.
- A level that loads badly is never played. The game asks for the tape to be rewound a little.
- Games use ZX0, whose author asks you to say so in your game's documentation. See [THIRD-PARTY.md](THIRD-PARTY.md).

## Memory

![The Memory tab, with a meter for each level and for the whole game](docs/images/studio-memory.png)

The bottom of the window always shows how full this level's tile pairs and sprites are, and the 128K's extra memory.
The Memory tab has the same for every level and the rest of the game. Its figures come from the same calculation as the
build's, a moment after each change. A meter turns orange, and says so, at 90%, and red when the game would not build.
A 48K title tune is cut to fit, so sound can look full without stopping the build.

The engine's own code has space set aside for it, so it is not in the figures.

## Level rules

- 256 unique left/right tile pairs per level. The editor shows the count.
- Neighbouring cells with different inks need a blank cell between them, and the same paper.
- Maps are 14 tiles high and 26 to 256 wide.
- All levels share the tiles, blocks and sprites. Each has its own map, player start, enemies, name and music.
- Finishing a level keeps the score, lives, armour and weapon, and refills health. Losing the last life ends the game,
  and the next one starts at level 1.

## Making a level

- **Tiles** carry the behaviour: Solid, Platform (jump up through it), Ladder, Rope, Hazard (2 damage), Exit
  and Crumble (a platform that vanishes half a second after it is stepped on, until the player loses a life).
- **Blocks** are 16x16 stamps of four tiles. The map stores tiles, so changing a block later does not change the map.
- **Pickups** are tiles too: Treasure (500 points), Potion (4 health), Armour (absorbs 4 hits), Weapon (double damage) and Life.
  They stay taken until the level is played afresh. A level holds 64 pickups and 64 crumbling tiles, none in the last column,
  and a pickup cannot sit right beside a crumbling tile.
- **Enemies** patrol the number of cells you choose. A level holds 32, but only three can be awake at once.
  The Sprites tab sets how each kind behaves (Patrol, Fly, Jump, or Swing for a rope), its health, damage and points.
- **A boss** has a level to itself, with no Exit: beating it completes the level. Place it with the Enemies tool, with a wide patrol.
  It needs a Shot sprite to throw. It walks towards the player, stops to wind up, and throws low and high shots by turns,
  to jump over and crouch under. A sword knocks them away. Below half its health it attacks more often.
- Ladders and ropes need a clear column each side, and cannot be in the first or last column.
- A standing jump rises 42 pixels, just over five tiles.
- The top of the map stops nothing: a jump goes over it and comes back down, and only a solid tile stops it early.
  A player who lands on something in the top three rows stands partly or wholly out of sight, so give a level a ceiling
  with no gaps if nobody should walk along the top of it. Climbing still stops at the top, and enemies stay below it.
- "Level checks" lists mistakes such as a missing exit. It cannot tell whether a level can be finished, but
  `tools/verify_player.py PROJECT.json GAME.sym GAME.sna solve` can: it searches for a route
  through every level and plays it. Use `fight` instead of `solve` to fight on the way, `lose` to check the game over,
  or `again` to lose on level 2 and start again.

## Sprite rules

- One player (24x24), one weapon (24x8 or 24x24), as many enemy and boss types as fit, and one shot (16x8) for bosses.
- A boss is 24x48 and takes most of a level's sprite memory: about 1,300 bytes for each different half of a pose.
  Halves that repeat are stored once, and halves that are symmetrical take half as much.
- Sprites take the colour of the scenery behind them, so keep busy solid colours away from the action.
- Flip and Move change the selected frame and its boxes. Pixels moved off one side come back on the other.
  Duplicate, under the list, copies a whole sprite, to start a new enemy from one you have.
- Enemies cost the most memory: each frame is stored eight times (four shifts, two directions).
  Only the kinds a level uses count towards that level, so different levels can have different enemies.
- The weapon's attack box hits enemies' body boxes, and enemies' attack boxes hit the player's body box.
  A frame with no body box uses the area of its ink. An enemy frame with no attack box uses its body box.
  A weapon frame with no attack box hits nothing.

## Title picture

![The Title tab, with an imported sunset as the game's title screen](docs/images/studio-title.png)

- The **Title** tab fills the title screen with a picture, which also shows while the game loads. Without one, the title screen
  shows the game's name and the keys. The picture replaces both, so put the name in it, and explain the keys somewhere else.
- **Import** takes a PNG, JPEG, GIF, BMP or WebP image, or a Spectrum screen (`.scr`), which is used exactly as it is.
  From the command line: `studio picture PROJECT.json FILE.scr`, or `none` to remove it.
- Images become 256x192 pixels, with two colours in each 8x8 square. "Mix colours with dots" makes shades between the Spectrum's
  colours. "Crop to fill the screen" loses the edges of an image that is not 4:3. Without it, all of the image shows, with black around it.
- PRESS SPACE TO START goes along the bottom line, unless you turn it off.
- **A 128K** shows the picture on every title screen. **A 48K** keeps it in what the effects and 48K tune leave of their 4,608 bytes.
  If it does not fit there, a 48K shows it only until the first game, and the game's name after that. The tab and the build say which.
  A picture with large plain areas takes the least room.

## High scores

![The high score table, with the last game's entry in yellow](docs/images/high-scores.png)

- The title screen and a table of the eight best scores take turns, eight seconds each, until SPACE or a joystick's button starts the game.
  The music carries on through the change on a 128K. On a 48K it stops for a moment.
- A game that beats a score in the table, whether won or lost, asks for up to three initials. Type them, use DELETE
  (CAPS SHIFT and 0) to go back, and press ENTER. With a joystick, up and down change the letter, fire goes on to the next and left goes back.
  Fire on a blank, or after the third, finishes. An equal score goes below the one that was there first.
- The table lasts until the computer is reset or switched off. It is not saved to tape. It starts with eight made-up names,
  from 8,000 points down to 500, which are in `engine/scores.asm`. The studio cannot change them.
- On a 48K with a title picture that does not fit in memory, the table waits until after the first game, because showing it
  would lose the picture.

## Sound

- **Music** is imported from the files trackers export for other players: YM (versions 2, 3, 5 and 6, packed or not)
  and PSG, at 50 steps a second. Tracker projects such as `.aks`, `.akg` and `.pt3` are not read, so export from the tracker.
  From the command line: `studio tune PROJECT.json title|LEVEL-NUMBER TUNE.ym`.
- **On a 128K** the title and each level can have a tune, and levels can share one. A tune can be up to 16K, and all of them 32K.
  They come last on the tape, so the game still starts, without music, if they are damaged. Sound effects borrow the third channel.
- **On a 48K** the title tune is a two-note version made from the same file: the lowest note and the loudest other one,
  with a drum where noise starts. Only effects play during the game, because drawing leaves no time for beeper music.
- **Effects** have up to 32 steps, 25 a second, each with a pitch, volume and noise. There are ten, one for each game event.
  A later one in the list takes over from an earlier one. On a 48K, volume is on or off and noise replaces the note.
- Effects and the 48K tune share 4,608 bytes. A tune too long for that is cut on the 48K, and the build says where.
- `game.sna` is a 48K snapshot, so it has no 128K music. Use `game128.sna` or the tape for that.

## Engine timing

Each step takes two frames. `tools/verify.sh` prints how close drawing gets to the beam.
The tightest cases are three enemies while the room scrolls, and the player changing pose while climbing among enemies. Check it after any engine change.
