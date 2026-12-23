"""Runs the engine's game logic beside tools/player_model.py and stops at the first difference.

usage: verify_player.py PROJECT.json GAME.sym GAME.sna random SEED STEPS [KEYS.txt]
       verify_player.py PROJECT.json GAME.sym GAME.sna solve [KEYS.txt]   find a way to the exit and play it
       verify_player.py PROJECT.json GAME.sym GAME.sna fight [KEYS.txt]   the same, fighting on the way
       verify_player.py PROJECT.json GAME.sym GAME.sna lose [KEYS.txt]    walk right until the game is over"""
import random
import sys

from skoolkit.simulator import Simulator
from skoolkit.simutils import PC, SP, T, from_snapshot
from skoolkit.snapshot import Snapshot

from zx import read_symbols, to_main_loop
from player_model import AIR, COMPLETE, DOWN, GAME_OVER, L, PLAYING, R, SLASH, SLASHING, UP, Level

PORTS = {0xDFFE: ((R, 1), (L, 2)), 0x7FFE: ((SLASH, 1),), 0xFBFE: ((UP, 1),), 0xFDFE: ((DOWN, 1),)}
SLOT = 10


class Engine:
    keys = 0

    def __init__(self, symbols, snapshot):
        self.sym = read_symbols(symbols)
        self.sim = from_snapshot(Simulator, Snapshot.get(snapshot))
        self.sim.set_tracer(self)
        self.r, self.mem = self.sim.registers, self.sim.memory
        to_main_loop(self.sim, self.sym)
        self.mem[self.sym["sound_due"]] = 0
        self.slowest = 0
        self.checked, self.pairs = None, {}

    def read_port(self, registers, port):
        return 0xBF & ~sum(bit for key, bit in PORTS.get(port, ()) if self.keys & key)

    def write_port(self, registers, port, value, offset=0):
        pass

    def step(self, keys):
        """Call update_sprites as the main loop would."""
        self.keys = keys
        r, start = self.r, self.r[T]
        r[SP] -= 2
        self.mem[r[SP]], self.mem[r[SP] + 1] = self.sym["main_loop"] & 255, self.sym["main_loop"] >> 8
        r[PC] = self.sym["update_sprites"]
        while r[PC] != self.sym["main_loop"]:
            self.sim.run(r[PC])
            if r[T] - start > 1_000_000:
                sys.exit("FAIL the engine is stuck")
        self.slowest = max(self.slowest, r[T] - start)

    def byte(self, name, offset=0):
        return self.mem[self.sym[name] + offset]

    def word(self, name, offset=0):
        return self.byte(name, offset) + 256 * self.byte(name, offset + 1)

    def state(self):
        b, mode = self.byte, self.byte("player_mode")
        doing = b("game_state")
        out = {"sound": b("sound_due"), "x": self.word("player"), "y": b("player", 2), "facing": b("player", 3), "doing": doing, "camera": self.word("camera_x"),
               "health": b("health"), "armour": b("armour"), "power": b("weapon_power"), "safe": b("player_safe"), "lives": b("lives"),
               "score": sum(int(f"{b('score', i):02x}") * 100 ** i for i in range(3)) * 10}
        if doing == PLAYING:
            out |= {"mode": mode, "arc": b("arc_position") if mode == AIR else 0, "frame": b("player", 4)}
        self.mem[self.sym["sound_due"]] = 0     # as the main loop does each step
        out["foes"] = []
        for i in range(self.sym["ENEMY_COUNT"]):
            e, s = 16 * i, SLOT * i
            out["foes"].append((b("slots", s), self.word("enemies", e), *(b("enemies", e + n) for n in (2, 3, 4)),
                                b("slots", s + 1), b("slots", s + 5)) if b("enemies", e + 5) else None)
        return out

    def map_fault(self, level, gone):
        """Each map cell is a pair: its own tile and the one to its right. Every pair must always mean the same tiles."""
        first = self.sym["MAP"]
        now = self.mem[first:first + 14 * 256]
        if (now, gone) == self.checked:
            return None
        tile = lambda c, r: level.empty if (c, r) in gone else level.tiles[r][c]
        for r in range(14):
            for c in range(level.columns - 1):
                pair, tiles = now[r * 256 + c], (tile(c, r), tile(c + 1, r))
                look = level.look(*tiles)
                if self.pairs.setdefault(pair, look) != look:
                    return f"map cell {c},{r} is {self.pairs[pair]}, should be {look}"
                if self.mem[self.sym["PAIR_FLAGS"] + pair] & 127 != level.flags[tiles[0]] & 127:
                    return f"map cell {c},{r} has the wrong flags"
        self.checked = now, gone


def expected(level, s):
    out = {n: getattr(s, n) for n in ("sound", "x", "y", "facing", "doing", "camera", "health", "armour", "power", "safe", "lives", "score")}
    if s.doing == PLAYING:
        out |= {"mode": s.mode, "arc": s.arc if s.mode == AIR else 0, "frame": level.player.animation(s.anim)[s.at][0]}
    out["foes"] = [f and (f.spawn, f.x, f.y, f.facing, level.spawns[f.spawn][0].animation("walk")[f.at][0], f.blink, f.health) for f in s.foes]
    return out


def random_keys(seed, count):
    rng, keys = random.Random(seed), []
    while len(keys) < count:
        held = rng.choices((R, R | UP, L, L | UP, UP, DOWN, SLASH, 0, rng.randrange(32)), (9, 8, 4, 3, 4, 3, 5, 1, 3))[0]
        keys += [held] * (rng.randrange(1, 24) if held != SLASH else 2)
    return keys


def main():
    project, symbols, snapshot, what = sys.argv[1:5]
    level, engine = Level(project), Engine(symbols, snapshot)
    wanted = None
    if what == "random":
        keys = random_keys(int(sys.argv[5]), int(sys.argv[6]))
    elif what == "lose":
        s, keys, wanted = level.start, [], GAME_OVER
        while s.doing != GAME_OVER and len(keys) < 4000:
            s = level.step(s, R)
            keys.append(R)
        keys += [0] * 20
    else:
        keys = level.solve() if what == "solve" else level.fight_through()[0]
        wanted = COMPLETE
        if not keys:
            sys.exit("FAIL the exit cannot be reached")
        keys += [0] * 12
    save = sys.argv[7:] if what == "random" else sys.argv[5:]
    if save:
        open(save[0], "w").write(" ".join(map(str, keys)))
    s, seen, counts, furthest = level.start, set(), dict(hurt=0, lives=0, kills=0, taken=0, crumbled=0, games=0), 0
    for n, k in enumerate(keys):
        before, s = s, level.step(s, k)
        engine.step(k)
        got, want = engine.state(), expected(level, s)
        if got != want:
            sys.exit(f"FAIL step {n}, keys {k}: " + "; ".join(f"{name} is {got.get(name)}, should be {want.get(name)}"
                                                              for name in want if got.get(name) != want[name]))
        fault = engine.map_fault(level, s.gone)
        if fault:
            sys.exit(f"FAIL step {n}, keys {k}: {fault}")
        seen.add(s.mode)
        furthest = max(furthest, s.x)
        counts["hurt"] += s.hurt
        counts["lives"] += s.lives < before.lives
        counts["kills"] += s.status.count("beaten") > before.status.count("beaten")
        gained = len(s.gone - before.gone)
        crumbled = sum(level.cells[r][c] >> 6 & 1 for c, r in s.gone - before.gone)
        counts["crumbled"] += crumbled
        counts["taken"] += gained - crumbled
        counts["games"] += before.doing > 1 and s.doing == PLAYING
    print(f"PASS {len(keys)} steps, modes {sorted(seen)}, furthest x {furthest}, "
          + ", ".join(f"{name} {count}" for name, count in counts.items())
          + f", score {s.score}{', level completed' if s.doing == COMPLETE else ''}{', game over' if s.doing == GAME_OVER else ''}"
          f"; slowest step {engine.slowest} T")
    if wanted is not None and s.doing != wanted:
        sys.exit("FAIL it did not end as it should")


if __name__ == "__main__":
    main()
