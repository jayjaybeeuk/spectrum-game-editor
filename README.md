# Spectrum Studio

A tile and level editor that builds side-scrolling games for the ZX Spectrum 48K and 128K.
So far: tile, map, sprite and animation editors, and an engine that scrolls 2 pixels at 25 fps
with a player, a weapon and three enemies on screen. The player walks, jumps, crouches, climbs and
fights through a level made in the studio, with hazards, pickups, health, lives and a score.

| Folder | Contents |
|---|---|
| `src/Studio.App` | Avalonia editor |
| `src/Studio.Core` | Project model, level compiler, build pipeline |
| `src/Studio.Cli` | `studio new` and `studio build` |
| `engine` | Z80 engine (sjasmplus syntax) |
| `tools` | Checks against a simulated Spectrum |

## Set up (macOS)

    brew install dotnet@10
    git clone --branch v1.24.1 --recurse-submodules https://github.com/z00m128/sjasmplus .toolchain/sjasmplus-src
    make -C .toolchain/sjasmplus-src

On Windows, install the .NET 10 SDK and put `sjasmplus.exe` on PATH or beside the app.
`SPECTRUM_STUDIO_SJASMPLUS` can point to it anywhere else.

## Use

    . ./env.sh
    dotnet run --project src/Studio.App -- samples/test-room.json   # editor
    dotnet test tests/Studio.Tests                                  # unit and editor tests
    tools/verify.sh                                                 # engine on a simulated 48K and 128K

In the game, O and P walk, Q jumps and climbs up, A crouches and climbs down, and SPACE slashes.
Hold Q while falling to grab a ladder or rope. On a swinging rope, press Q again to jump off or A to let go.

`tools/verify.sh` also needs SkoolKit: `python3 -m venv .toolchain/py && .toolchain/py/bin/pip install skoolkit pillow`

## Level rules

- 256 unique left/right tile pairs per level. The editor shows the count.
- Neighbouring cells with different inks need a blank cell between them, and the same paper.
- Maps are 14 tiles high and 26 to 256 wide.

## Making a level

- **Tiles** carry the behaviour: Solid, Platform (jump up through it), Ladder, Rope, Hazard (2 damage), Exit
  and Crumble (a platform that vanishes half a second after it is stepped on, until the player loses a life).
- **Blocks** are 16x16 stamps of four tiles. The map stores tiles, so changing a block later does not change the map.
- **Pickups** are tiles too: Treasure (500 points), Potion (4 health), Armour (absorbs 4 hits), Weapon (double damage) and Life.
  They stay taken until a new game. A level holds 64 pickups and 64 crumbling tiles, none in the last column,
  and a pickup cannot sit right beside a crumbling tile.
- **Enemies** patrol the number of cells you choose. A level holds 32, but only three can be awake at once.
  The Sprites tab sets how each kind behaves (Patrol, Fly, Jump, or Swing for a rope), its health, damage and points.
- Ladders and ropes need a clear column each side, and cannot be in the first or last column.
- A standing jump rises 42 pixels, just over five tiles.
- "Level checks" lists mistakes such as a missing exit. It cannot tell whether a level can be finished, but
  `tools/verify_player.py PROJECT.json GAME.sym GAME.sna solve` can: it searches for a route
  and plays it. Use `fight` instead of `solve` to fight on the way, or `lose` to check the game over.

## Sprite rules

- One player (24x24), one weapon (24x8 or 24x24) and as many enemy types as fit.
- Sprites take the colour of the scenery behind them, so keep busy solid colours away from the action.
- Enemies cost the most memory: each frame is stored eight times (four shifts, two directions).
- The weapon's attack box hits enemies' body boxes, and enemies' attack boxes hit the player's body box.
  A frame with no body box uses the area of its ink. An enemy frame with no attack box uses its body box.
  A weapon frame with no attack box hits nothing.

## Engine timing

Each step takes two frames. `tools/verify.sh` prints how close drawing gets to the beam.
The tightest case is three enemies while the room scrolls. Check it after any engine change.
