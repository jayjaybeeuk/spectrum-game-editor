"""Runs a built game in a contention-accurate simulator and checks what the TV would show.

usage: verify_scroll.py PROJECT.json GAME.sym SNAPSHOT [--steps N] [--gif OUT.gif]

Each game step must appear, complete, on exactly the two frames it is due. The expected picture
is drawn here directly from the project file, not from the compiled tile pairs or sprite data.
The tape GAME.tap beside the symbols supplies later levels to a 48K. What shows while levels change is not checked.
Needs SkoolKit (GPL, test-time only).
"""
import argparse
import os
import sys

from skoolkit.cmiosimulator import CMIOSimulator
from skoolkit.pagingtracer import Memory
from skoolkit.simutils import FRAME_DURATIONS, PC, T, IFF, HALT, from_snapshot
from skoolkit.snapshot import Snapshot

from zx import Machine, Tape, pass_step, read_levels, read_symbols, screen_text, to_main_loop, word

COLS, ROWS, LEFT = 26, 14, 3
LINE_T = {0: 224, 1: 228}
FIRST_PIXEL_T = {0: 14336, 1: 14362}


class Beam:
    """Applies screen writes in time order against the moment the ULA reads each byte."""

    def __init__(self, is128):
        self.line_t, self.first = LINE_T[is128], FIRST_PIXEL_T[is128]
        self.frame_t = FRAME_DURATIONS[is128]
        self.writes = []

    def fetch(self, y, col):
        return self.first + y * self.line_t + col // 2 * 8 + col % 2 * 2

    def show(self, before, writes):
        """Return (pixels, attrs) as displayed: attrs are per line because the ULA rereads them."""
        pixels = [[before[pixel_addr(y) - 0x4000 + c] for c in range(32)] for y in range(192)]
        attrs = [[before[0x1800 + y // 8 * 32 + c] for c in range(32)] for y in range(192)]
        for t, a, v in writes:
            c = a & 31
            if a < 0x5800:
                y = ((a >> 5) & 0xC0) | ((a >> 2) & 0x38) | ((a >> 8) & 7)
                if t < self.fetch(y, c):
                    pixels[y][c] = v
            elif a < 0x5B00:
                top = (a - 0x5800) // 32 * 8
                for y in range(top, top + 8):
                    if t < self.fetch(y, c) + 1:
                        attrs[y][c] = v
        return pixels, attrs


def pixel_addr(y):
    return 0x4000 | (y & 0xC0) << 5 | (y & 7) << 8 | (y & 0x38) << 2


def colour(value, bright):
    level = 255 if bright else 215
    return (level * (value >> 1 & 1), level * (value >> 2 & 1), level * (value & 1))


class Room:
    def __init__(self, data):
        self.tiles = []
        for t in data["tiles"]:
            bits = [[p == "#" for p in row] for row in t["pixels"]]
            ink, paper = colour(t["ink"], t["bright"]), colour(t["paper"], t["bright"])
            self.tiles.append((bits, ink, paper, not any(map(any, bits))))
        self.map = [[int(r[i:i + 2], 16) for i in range(0, len(r), 2)] for r in data["map"]]
        flags = [t.get("flags", "None") for t in data["tiles"]]
        self.empty = next((i for i, t in enumerate(self.tiles) if t[3] and flags[i] == "None"), 0)
        self.sprites = [Sprite(s) for s in data.get("sprites") or []]
        by_role = lambda role: [Sprite(s) for s in data.get("sprites") or [] if s["role"] == role]
        self.player, self.weapon = by_role("Player"), by_role("Weapon")
        self.cache, self.halves, self.name = {}, {}, data["name"]
        self.boss = next((s["enemy"]["health"] for e in data.get("enemies") or [] for s in [data["sprites"][e["sprite"]]] if s["role"] == "Boss"), 0)

    def sprite(self, index, enemy_count, which):
        if index < enemy_count:
            return self.half(int(which[:-1])) if which[-1] == "t" else self.half(int(which), 1) if self.sprites[int(which)].height == 48 else self.sprites[int(which)]
        return (self.player if index == enemy_count else self.weapon)[0]

    def half(self, index, lower=0):
        """A boss is two sprites as far as the engine is concerned."""
        if (index, lower) not in self.halves:
            whole, part = self.sprites[index], Sprite.__new__(Sprite)
            part.frames, part.height = [f[24 * lower:24 * lower + 24] for f in whole.frames], 24
            self.halves[index, lower] = part
        return self.halves[index, lower]

    def picture(self, state):
        if state in self.cache:
            return self.cache[state]
        x, entities, gone = state
        # Tiles that crumbled or were picked up leave the first empty tile behind.
        level = [[self.empty if (c, r) in gone else t for c, t in enumerate(row)] for r, row in enumerate(self.map)]
        bits = [[self.tiles[level[y // 8][p // 8]][0][y % 8][p % 8] for p in range(x, x + COLS * 8)]
                for y in range(ROWS * 8)]
        enemy_count = len(entities) - 2
        drawn = []
        for i, (ex, ey, facing, frame, kind, which) in enumerate(entities):
            if kind and kind < 128:     # bit 7 hides a sprite that is blinking
                sprite = self.sprite(i, enemy_count, which)
                drawn.append((sprite.feet_row(frame, ey, 2 if i >= enemy_count else 1), i, sprite, ex - x, ey, facing, frame))
        for _, _, sprite, sx, sy, facing, frame in sorted(drawn, key=lambda d: d[:2]):
            for y, row in enumerate(sprite.frames[frame]):
                for px, p in enumerate(reversed(row) if facing else row):
                    if p != "." and 0 <= sx + px < COLS * 8 and sy + y >= 0:
                        bits[sy + y][sx + px] = p == "#"
        rows = []
        for y in range(ROWS * 8):
            out = []
            for c in range(COLS):
                left = self.tiles[level[y // 8][x // 8 + c]]
                right = self.tiles[level[y // 8][min(x // 8 + c + 1, len(level[0]) - 1)]]
                _, ink, paper, _ = right if left[3] else left
                out += [ink if b else paper for b in bits[y][c * 8:c * 8 + 8]]
            rows.append(out)
        self.cache[state] = rows
        return rows


class Sprite:
    def __init__(self, data):
        self.frames = [self.solid(f["pixels"], data["outline"]) for f in data["frames"]]
        self.height = data["height"]

    @staticmethod
    def solid(rows, outline):
        """Mark clear pixels that touch ink as paper when the sprite has an outline."""
        h, w = len(rows), len(rows[0])
        near = lambda x, y: any(rows[j][i] == "#" for j in range(max(0, y - 1), min(h, y + 2))
                                for i in range(max(0, x - 1), min(w, x + 2)))
        return ["".join("o" if p == "." and outline and near(x, y) else p for x, p in enumerate(row))
                for y, row in enumerate(rows)]

    def feet_row(self, frame, y, step):
        used = [i for i, row in enumerate(self.frames[frame]) if row.strip(".")]
        bottom = (used[-1] // step + 1) * step - 1 if used else step - 1
        return (y + bottom) // 8


def read_route(source):
    """Keys held on each step, as a list of strings."""
    if "*" in source:
        return [keys for part in source.split() for keys, n in [part.split("*")] for _ in range(int(n))]
    return ["".join(k for bit, k in enumerate("POSQA") if int(v) >> bit & 1) for v in open(source).read().split()]


def displayed(pixels, attrs):
    rows = []
    for y in range(ROWS * 8):
        row = []
        for c in range(LEFT, LEFT + COLS):
            a, b = attrs[y][c], pixels[y][c]
            ink, paper = colour(a & 7, a & 64), colour(a >> 3 & 7, a & 64)
            row += [ink if b & (0x80 >> i) else paper for i in range(8)]
        rows.append(row)
    return rows


def main():
    p = argparse.ArgumentParser()
    p.add_argument("project"), p.add_argument("symbols"), p.add_argument("snapshot")
    p.add_argument("--steps", type=int, default=24)
    p.add_argument("--x", type=int, help="start with the camera here")
    p.add_argument("--key", default="", help="hold these keys: O, P, Q, A, S for space")
    p.add_argument("--route", help="a file of keys for each step, from verify_player.py, or QP*3 S*2 and so on")
    p.add_argument("--player", type=int, help="start with the player here")
    p.add_argument("--player-y", type=int, help="and at this height, which can be below 0")
    p.add_argument("--floor", action="store_true", help="put every sprite as low as it can stand, the slowest case")
    p.add_argument("--enemy-y", type=int, help="put the enemies at this height, each one line lower than the last")
    p.add_argument("--reserve", type=int, default=0, help="fail unless this many T-states are left for sprites")
    p.add_argument("--gif")
    a = p.parse_args()
    rooms = [Room(level) for level in read_levels(a.project)]
    sym = read_symbols(a.symbols)
    room = rooms[sym["FIRST_LEVEL"]]
    tape = Tape(os.path.join(os.path.dirname(a.symbols), "game.tap"), sym)

    snap = Snapshot.get(a.snapshot)
    sim = from_snapshot(CMIOSimulator, snap)
    is128 = int(isinstance(sim.memory, Memory))
    frame_t = FRAME_DURATIONS[is128]
    beam = Beam(is128)
    r, mem = sim.registers, sim.memory
    log = beam.writes
    slack = []                          # time from each write to the beam showing that line

    # Log every write to the screen with its time.
    if is128:
        class Logged(Memory):
            def __setitem__(self, i, v):
                if 0x4000 <= i < 0x5B00:
                    log.append((r[T] + 11, i, v))
                Memory.__setitem__(self, i, v)
        mem.__class__ = Logged
        screen = lambda: list(mem.banks[5][:0x1B00])
    else:
        screen = lambda: list(mem[0x4000:0x5B00])
        opcodes = sim.opcodes
        class LoggedList(list):
            def __setitem__(self, i, v):
                if type(i) is int and 0x4000 <= i < 0x5B00:
                    log.append((r[T] + 11, i, v))
                list.__setitem__(self, i, v)
        sim = CMIOSimulator(LoggedList(mem), None, None, {"frame_duration": frame_t, "int_active": 32})
        sim.registers[:] = r[:]
        r, mem = sim.registers, sim.memory
    tracer = Machine(sim)

    # Run the set-up code up to the main loop.
    to_main_loop(sim, sym)
    def poke(address, value):
        mem[address], mem[address + 1] = value & 255, value >> 8

    sprites = sym.get("HAS_PLAYER")
    count = sym["ENEMY_COUNT"] + 2 if sprites else 0
    if a.x is not None:
        poke(sym["camera_x"], a.x)
    if a.player is not None:
        poke(sym["player"], a.player)
        poke(sym["camera_x"], max(0, min(a.player - 88, word(mem, sym["LV_MAX_CAMERA_X"]))))
        base = word(mem, sym["camera_x"])
        for i in range(count - 2):
            e = sym["enemies"] + 16 * i
            poke(e, base + 60 + 50 * i), poke(e + 12, base + 2), poke(e + 14, base + 180)
    if a.player_y is not None:
        mem[sym["player"] + 2] = a.player_y & 255
    if a.floor:
        for i in range(count - 1):      # the player needs a row to stand on
            mem[sym["enemies"] + 16 * i + 2] = ROWS * 8 - (32 if i == count - 2 else 24)
    if a.enemy_y is not None:
        for i in range(count - 2):
            mem[sym["enemies"] + 16 * i + 2] = min(a.enemy_y + i, ROWS * 8 - 24)
    route = read_route(a.route) if a.route else None
    tracer.keys = route[0] if route else a.key
    step = 0
    kinds = {sym[f"enemy{i}{t}_frames"]: f"{i}{t}" for i in range(len(room.sprites)) for t in ("", "t") if f"enemy{i}{t}_frames" in sym}

    def state():
        out = []
        for i in range(count):
            e = [mem[sym["enemies"] + 16 * i + n] for n in range(6)]
            which = mem[sym["enemies"] + 16 * i + 6] + 256 * mem[sym["enemies"] + 16 * i + 7]
            x = e[0] + 256 * e[1]
            out.append((x - 65536 if x > 32767 else x, e[2] - 256 if e[2] > 127 else e[2], *e[3:], kinds.get(which)))
        gone = frozenset()
        now = [mem[i] for i in range(sym["MAP"], sym["MAP"] + ROWS * 256)] if changes else first_map
        if now != first_map:
            gone = frozenset((i & 255, i >> 8) for i, (a, b) in enumerate(zip(first_map, now))
                             if a != b and mem[sym["PAIR_FLAGS"] + a] != mem[sym["PAIR_FLAGS"] + b])
        return mem[sym["camera_x"]] + 256 * mem[sym["camera_x"] + 1], tuple(out), gone

    def status_faults():
        """Read the status display off the screen and compare it with the game's own numbers."""
        text = lambda *where: screen_text(mem, *where)
        cells = lambda row, column, n: [mem[0x5800 + row * 32 + column + i] for i in range(n)]
        value = lambda name: mem[sym[name]]
        faults = []
        def compare(name, got, want):
            if got != want:
                faults.append(f"{name} shows {got!r}, should be {want!r}")
        if not value("status_due"):
            points = "".join(f"{mem[sym['score'] + i]:02x}" for i in (2, 1, 0))
            compare("status", text(17, 4, 25), f"SCORE {points}0     LIVES {value('lives')}")
            compare("health", cells(19, 11, 8), [0x44] * value("health") + [1] * (8 - value("health")))
            compare("armour", cells(19, 20, 6), [0x45 if value("armour") else 1] * 6)
            if room.boss:
                left = mem[sym["slots"] + 5]
                compare("boss", text(23, 4, 4), "BOSS")
                compare("boss health", cells(23, 11, room.boss), [0x42] * left + [1] * (room.boss - left))
            else:
                compare("boss row", text(23, 4, 24), " " * 24)
            compare("weapon", cells(19, 27, 3), [0x46 if value("weapon_power") > 1 else sym["HUD_ATTR"]] * 3)
        if not value("message_left"):
            wanted = {2: " YOU HAVE WON - PRESS SPACE " if room is rooms[-1] else "LEVEL COMPLETE - PRESS SPACE", 3: "  GAME OVER - PRESS SPACE   "}.get(value("game_state"), room.name.ljust(28)[:28])
            compare("message", text(21, 4, 28), wanted)
        return faults

    changes = sym.get("CRUMBLE_CELLS", 0) + sym.get("PICKUP_CELLS", 0)
    first_map = [mem[i] for i in range(sym["MAP"], sym["MAP"] + ROWS * 256)]
    status, quiet, leaving, levels = {}, set(), False, 1
    log.clear()
    before = screen()
    frame = r[T] // frame_t
    shown, stats, due, due_first = [], [], {}, set()
    first_frame = frame
    accept = sim.accept_interrupt
    render_start = busy = 0
    while len(shown) < a.steps * 2 + 2:
        pc = r[PC]
        if pc == sym.get("leave_level"):
            quiet_from, render_start, leaving = render_start // frame_t + 3 - first_frame, 0, True
        elif leaving and pc == sym["main_loop"]:
            quiet.update(range(quiet_from, r[T] // frame_t + 3 - first_frame))
            leaving, levels, sym = False, levels + 1, sym.of_level(mem[sym["level_here"]])
            room = rooms[mem[sym["level_here"]]]
            kinds = {sym[f"enemy{i}{t}_frames"]: f"{i}{t}" for i in range(len(room.sprites)) for t in ("", "t") if f"enemy{i}{t}_frames" in sym}
            first_map = [mem[i] for i in range(sym["MAP"], sym["MAP"] + ROWS * 256)]
            step += 1
            if route:
                tracer.keys = route[min(step, len(route) - 1)]
        if pc == sym["render"]:
            render_start = r[T]
            due_first.add(render_start // frame_t + 1 - first_frame)
            due[render_start // frame_t + 1 - first_frame] = due[render_start // frame_t + 2 - first_frame] = room, state()
        elif pc == sym["render_end"]:
            render_stop = r[T]
        elif pc == sym["main_loop"] and render_start:
            busy = max(busy, r[T] - render_stop)
            stats.append((render_start % frame_t, render_stop - render_start,
                          frame_t * 2 - (r[T] - render_start // frame_t * frame_t)))
            if sprites and step > 8:
                for fault in status_faults():
                    status.setdefault(fault, step)
            render_start = 0
            step += 1
            if route:
                tracer.keys = route[min(step, len(route) - 1)]
        if leaving and pc in (sym["title_screen"], Tape.ENTRY):
            pass_step(sim, sym, tape)
        else:
            sim.run(pc)
        if r[IFF] and r[T] % frame_t < 32:
            accept(r, mem, pc)
        if r[T] // frame_t != frame:
            start = frame * frame_t
            writes = [(t - start, ad, v) for t, ad, v in log]
            if len(shown) >= 4:
                for t, ad, _ in writes:
                    y = (ad - 0x5800) // 32 * 8 if ad >= 0x5800 else (ad >> 5 & 0xC0) | (ad >> 2 & 0x38) | (ad >> 8 & 7)
                    # Drawing for this showing ends in the frame it is shown in.
                    if y < ROWS * 8 and LEFT <= ad & 31 < LEFT + COLS and len(shown) in due and len(shown) - 1 not in due_first:
                        slack.append(beam.fetch(y, ad & 31) - t)
            shown.append(beam.show(before, [w for w in writes if w[0] < frame_t]))
            log[:] = [w for w in log if w[0] >= start + frame_t]
            before = screen()
            frame = r[T] // frame_t

    failures, seen = [], []
    for n, (pixels, attrs) in enumerate(shown):
        if n < 4:                       # start-up, and positions set by this script
            continue
        if n not in due and n in quiet:
            continue
        if n not in due:
            failures.append(f"frame {n}: no game step was due, so the engine ran late")
            continue
        due_room, view = due[n]
        got, want = displayed(pixels, attrs), due_room.picture(view)
        seen.append(view[0])
        if got != want:
            bad = [y for y in range(ROWS * 8) if got[y] != want[y]]
            failures.append(f"frame {n}: lines {bad[0]}-{bad[-1]} are wrong, camera {view[0]}")
        for y in range(ROWS * 8):
            for c in (*range(LEFT), *range(LEFT + COLS, 32)):
                if attrs[y][c]:
                    failures.append(f"frame {n}: colour outside the window at line {y}, column {c}")

    failures += [f"step {n}: {fault}" for fault, n in status.items()]
    least = min(slack)
    print(f"{'128K' if is128 else '48K'}: {len(seen)} frames shown, cameras {seen[0]}..{seen[-1]}"
          + (f", {levels} level starts" if levels > 1 else "") + (f", the tape said {tape.prompts}" if tape.prompts else ""))
    print(f"  render starts at T={stats[0][0]}, takes {min(s[1] for s in stats)}-{max(s[1] for s in stats)} T")
    print(f"  sound: {'music and effects on the chip' if is128 and mem[sym['music_bank']] else 'effects only'}")
    print(f"  left before the beam returns: {least} T, at the tightest line")
    print(f"  left after game logic, which takes up to {busy} T: {min(s[2] for s in stats)} T")
    if least < a.reserve:
        failures.append(f"less than {a.reserve} T left before the beam returns")
    for f in failures[:8]:
        print("  FAIL", f)
    if a.gif:
        save_gif(shown[4:], a.gif)
    print("  PASS" if not failures else f"  {len(failures)} failures")
    return bool(failures)


def save_gif(shown, path):
    from PIL import Image
    images = []
    for pixels, attrs in shown[::2]:
        image = Image.new("RGB", (256, 192))
        image.putdata([
            colour(at & 7, at & 64) if pixels[y][c] & (0x80 >> i) else colour(at >> 3 & 7, at & 64)
            for y in range(192) for c in range(32) for at in (attrs[y][c],) for i in range(8)])
        images.append(image.resize((512, 384), Image.NEAREST))
    images[0].save(path, save_all=True, append_images=images[1:], duration=40, loop=0)


if __name__ == "__main__":
    sys.exit(main())
