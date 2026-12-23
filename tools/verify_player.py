"""Runs the engine's game logic beside tools/player_model.py and stops at the first difference.

usage: verify_player.py PROJECT.json GAME.sym GAME.sna random SEED STEPS
       verify_player.py PROJECT.json GAME.sym GAME.sna solve [KEYS.txt]   find a way to the exit and play it"""
import random
import sys

from skoolkit.simulator import Simulator
from skoolkit.simutils import PC, SP, T, from_snapshot
from skoolkit.snapshot import Snapshot

from player_model import AIR, DOWN, L, R, SLASH, UP, Level

PORTS = {0xDFFE: ((R, 1), (L, 2)), 0x7FFE: ((SLASH, 1),), 0xFBFE: ((UP, 1),), 0xFDFE: ((DOWN, 1),)}


class Engine:
    keys = 0

    def __init__(self, symbols, snapshot):
        self.sym = {n: int(v, 16) for n, _, v in (l.partition(": EQU ") for l in open(symbols)) if v}
        self.sim = from_snapshot(Simulator, Snapshot.get(snapshot))
        self.sim.set_tracer(self)
        self.r, self.mem = self.sim.registers, self.sim.memory
        while self.r[PC] != self.sym["main_loop"]:
            self.sim.run(self.r[PC])
        self.slowest = 0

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

    def state(self):
        m, s = self.mem, self.sym
        mode = m[s["player_mode"]]
        return (m[s["player"]] + 256 * m[s["player"] + 1], m[s["player"] + 2], mode,
                m[s["arc_position"]] if mode == AIR else 0, bool(m[s["level_done"]]))


def main():
    project, symbols, snapshot, what = sys.argv[1:5]
    level, engine = Level(project), Engine(symbols, snapshot)
    if what == "solve":
        keys = level.solve()
        if keys is None:
            sys.exit("FAIL the exit cannot be reached")
        if len(sys.argv) > 5:
            open(sys.argv[5], "w").write(" ".join(map(str, keys)))
    else:
        rng, keys = random.Random(int(sys.argv[5])), []
        while len(keys) < int(sys.argv[6]):
            held = rng.choices((R, R | UP, L, L | UP, UP, DOWN, SLASH, 0, rng.randrange(32)), (9, 7, 4, 3, 4, 4, 1, 1, 3))[0]
            keys += [held] * rng.randrange(1, 24)
    model, lost, seen, furthest = level.start, 0, set(), 0
    for n, k in enumerate(keys):
        model = level.step(model, k)
        engine.step(k)
        if model.lost:
            model, lost = level.start, lost + 1
        want = (model.x, model.y, model.mode, model.arc if model.mode == AIR else 0, model.done)
        if engine.state() != want:
            sys.exit(f"FAIL step {n}, keys {k}: the engine has x, y, mode, arc, done = {engine.state()}, the model has {want}")
        seen.add(model.mode)
        furthest = max(furthest, model.x)
    print(f"PASS {len(keys)} steps, {lost} restarts, modes {sorted(seen)}, furthest x {furthest}"
          f"{', level completed' if model.done else ''}; slowest step {engine.slowest} T")
    if what == "solve" and not model.done:
        sys.exit("FAIL the route did not complete the level")


if __name__ == "__main__":
    main()
