"""Runs the engine's game logic beside tools/player_model.py and stops at the first difference.

The tape GAME.tap beside the symbols supplies later levels to a 48K.
usage: verify_player.py PROJECT.json GAME.sym GAME.sna random SEED STEPS [KEYS.txt]
       verify_player.py PROJECT.json GAME.sym GAME.sna solve [KEYS.txt]   find a way to the exit and play it
       verify_player.py PROJECT.json GAME.sym GAME.sna fight [KEYS.txt]   the same, fighting on the way
       verify_player.py PROJECT.json GAME.sym GAME.sna lose [KEYS.txt]    walk right until the game is over
       verify_player.py PROJECT.json GAME.sym GAME.sna edge [KEYS.txt]    beat an enemy at the level's left edge
       verify_player.py PROJECT.json GAME.sym GAME.sna top [KEYS.txt]     jump over the top, then under a ceiling, then solve
       verify_player.py PROJECT.json GAME.sym GAME.sna again [KEYS.txt]   lose on the second level, then start a new game"""
import os
import random
import sys

from skoolkit.simulator import Simulator
from skoolkit.simutils import PC, SP, T, from_snapshot
from skoolkit.snapshot import Snapshot

from zx import NEXT_LEVEL, Machine, Tape, read_symbols, to_main_loop, word
from player_model import AIR, BODY, COMPLETE, DOWN, GAME_OVER, GROUND, L, PAUSE, PLAYING, R, SLASH, SLASHING, SOLID, UP, Level

SLOT = 10
RISE = 42       # how far a jump goes up when nothing is in the way
EDGE = 12       # a sword held to the left from here starts outside the level


class Engine:
    def __init__(self, symbols, snapshot):
        self.sym = read_symbols(symbols)
        self.sim = from_snapshot(Simulator, Snapshot.get(snapshot))
        self.machine, self.tape = Machine(self.sim), Tape(os.path.join(os.path.dirname(symbols), "game.tap"), self.sym)
        self.r, self.mem = self.sim.registers, self.sim.memory
        to_main_loop(self.sim, self.sym)
        self.mem[self.sym["sound_due"]] = 0
        self.slowest = 0
        self.checked, self.pairs = None, {}

    def step(self, keys):
        """Call update_sprites as the main loop would."""
        self.machine.keys = "".join(k for bit, k in enumerate("POSQA") if keys >> bit & 1)
        r, start = self.r, self.r[T]
        r[SP] -= 2
        self.mem[r[SP]], self.mem[r[SP] + 1] = self.sym["main_loop"] & 255, self.sym["main_loop"] >> 8
        r[PC] = self.sym["update_sprites"]
        while r[PC] != self.sym["main_loop"]:
            self.sim.run(r[PC])
            if r[T] - start > 1_000_000:
                sys.exit("FAIL the engine is stuck")
        self.slowest = max(self.slowest, r[T] - start)
        if self.byte("restart_due") >= NEXT_LEVEL:
            r[PC] = self.sym["leave_level"]
            r[0] = self.byte("restart_due")
            to_main_loop(self.sim, self.sym, tape=self.tape)
            self.sym = self.sym.of_level(self.byte("level_here"))
            self.checked, self.pairs = None, {}

    def byte(self, name, offset=0):
        return self.mem[self.sym[name] + offset]

    def word(self, name, offset=0):
        return word(self.mem, self.sym[name] + offset)

    def state(self):
        b, mode = self.byte, self.byte("player_mode")
        doing = b("game_state")
        out = {"level": b("level_here"), "sound": b("sound_due"), "x": self.word("player"), "y": (b("player", 2) + 128) % 256 - 128, "facing": b("player", 3), "doing": doing, "camera": self.word("camera_x"),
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
        now = [self.mem[i] for i in range(first, first + 14 * 256)]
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
    out = {"level": s.level.number} | {n: getattr(s, n) for n in ("sound", "x", "y", "facing", "doing", "camera", "health", "armour", "power", "safe", "lives", "score")}
    if s.doing == PLAYING:
        out |= {"mode": s.mode, "arc": s.arc if s.mode == AIR else 0, "frame": level.player.animation(s.anim)[s.at][0]}
    out["foes"] = [f and not f.hidden and (f.spawn, f.x, f.y, f.facing, level.spawns[f.spawn][0].animation(f.anim)[f.at][0], f.blink, f.health) or None
                   for f in s.foes]
    if level.boss and out["foes"][0]:           # the engine has it in two halves, and the lower one is in charge
        n, x, y, *rest, health = out["foes"][0]
        out["foes"][:2] = (n, x, y + 24, *rest, health), (1, x, y, *rest, level.boss[0].health)
    return out


def random_keys(seed, count):
    rng, keys = random.Random(seed), []
    while len(keys) < count:
        held = rng.choices((R, R | UP, L, L | UP, UP, DOWN, SLASH, 0, rng.randrange(32)), (9, 8, 4, 3, 4, 3, 5, 1, 3))[0]
        keys += [held] * (rng.randrange(1, 24) if held != SLASH else 2)
    return keys


def main():
    project, symbols, snapshot, what = sys.argv[1:5]
    engine = Engine(symbols, snapshot)
    levels = Level.read(project)
    level = levels[engine.byte("level_here")]
    for each in levels:                         # a build to test one level starts every game there
        each.first = level
    wanted = None
    if what == "random":
        keys = random_keys(int(sys.argv[5]), int(sys.argv[6]))
    elif what == "lose":
        s, keys, wanted = level.start, [], GAME_OVER
        while s.doing != GAME_OVER and len(keys) < 4000:
            s = level.step(s, R)
            keys.append(R)
        keys += [0] * 20
    elif what == "edge":
        s, keys, beaten = level.start, [], False
        while len(keys) < 400 and not beaten:
            keys.append(L if s.x > EDGE else SLASH if len(keys) % 20 == 0 else 0)
            s = level.step(s, keys[-1])
            beaten = s.x <= EDGE and "beaten" in s.status
        if not beaten or s.lives < 3:
            sys.exit("FAIL no enemy can be beaten at the left edge")
    elif what == "top":
        s, keys, wanted = level.step(level.start, 0), [0], COMPLETE
        def jump(s):
            heights, start = [], s.y
            while not heights or s.mode != GROUND and len(heights) < 99:
                s = level.step(s, UP)
                keys.append(UP)
                heights.append(s.y)
            keys.append(0)
            return level.step(s, 0), start - min(heights), s.y == start
        s, rose, landed = jump(s)
        if s.y - rose >= 0 or rose != RISE or not landed:
            sys.exit(f"FAIL a jump under an open top rose {rose} pixels from height {s.y}, should be {RISE}")
        while not all(level.at(s, s.x + dx, 0) & SOLID for dx in BODY):
            s = level.step(s, R)
            keys.append(R)
        s, rose, landed = jump(s)
        if s.y - rose != 8 or not landed:
            sys.exit(f"FAIL a jump under a ceiling in the top row rose {rose} pixels from height {s.y}")
        keys += level.solve(s) or sys.exit("FAIL the exit cannot be reached")
        keys += [0] * PAUSE
    elif what == "again":
        keys, s = level.fight_through()
        keys += [0] * PAUSE + [SLASH]
        for held in keys[-PAUSE - 1:]:
            s = level.step(s, held)
        def lose_life(start, seed):
            t, tried = start, []
            for held in random_keys(seed, 700):
                t = t.level.step(t, held)
                tried.append(held)
                if t.lives < start.lives or t.doing == GAME_OVER:
                    break
            return t.lives == start.lives and t.doing != GAME_OVER, len(tried), seed, tried, t
        for _ in range(12):
            if s.doing != GAME_OVER:            # the quickest of several clumsy players
                *_, more, s = min((lose_life(s, seed) for seed in range(12)), key=lambda found: found[:3])
                keys += more
        if s.level is level or s.doing != GAME_OVER:
            sys.exit("FAIL the game was not lost on the second level")
        keys += [0] * PAUSE + [SLASH] + [0] * 4 + [R] * 60
        wanted = PLAYING
    else:
        keys = level.whole_game(what == "fight")
        wanted = COMPLETE
        if not keys:
            sys.exit("FAIL the exit cannot be reached")
        keys += [0] * PAUSE
    save = sys.argv[7:] if what == "random" else sys.argv[5:]
    if save:
        open(save[0], "w").write(" ".join(map(str, keys)))
    s, seen, counts, furthest = level.start, set(), dict(hurt=0, lives=0, kills=0, taken=0, crumbled=0, games=0, levels=0), 0
    for n, k in enumerate(keys):
        before, s = s, level.step(s, k)
        level = s.level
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
        if before.doing > 1 and s.doing == PLAYING:
            counts["levels" if before.doing == COMPLETE and before.level.next else "games"] += 1
            continue
        counts["hurt"] += s.hurt
        counts["lives"] += s.lives < before.lives
        counts["kills"] += s.status.count("beaten") > before.status.count("beaten") or bool(level.boss and before.foes[0].health and not s.foes[0].health)
        gained = len(s.gone - before.gone)
        crumbled = sum(level.cells[r][c] >> 6 & 1 for c, r in s.gone - before.gone)
        counts["crumbled"] += crumbled
        counts["taken"] += gained - crumbled
    print(f"PASS {len(keys)} steps, modes {sorted(seen)}, furthest x {furthest}, "
          + ", ".join(f"{name} {count}" for name, count in counts.items())
          + f", score {s.score}{', won' if s.doing == COMPLETE and not s.level.next else ''}{', game over' if s.doing == GAME_OVER else ''}"
          f"; slowest step {engine.slowest} T" + (f"; the tape said {engine.tape.prompts}" if engine.tape.prompts else ""))
    if wanted is not None and s.doing != wanted or what == "again" and s.level.number:
        sys.exit("FAIL it did not end as it should")


if __name__ == "__main__":
    main()
