"""Forces an interrupt after every instruction of the drawing code, one run each, and checks
that the finished picture, and the sprite data it came from, never change.

usage: verify_interrupts.py GAME.sym GAME.sna [ROW ...]      background rows, default 0 7 13
       verify_interrupts.py GAME.sym GAME.sna sprites I/N    every sprite instruction, part I of N
Then "top" puts the player and weapon partly above the top of the screen.
End with "ay" to run it as a 128K does."""
import re
import sys
from skoolkit.cmiosimulator import CMIOSimulator
from skoolkit.simutils import IFF, PC, from_snapshot
from skoolkit.snapshot import Snapshot

from zx import read_symbols, to_main_loop

LEFT, RIGHT = 3, 29


class Tracer:
    slash = False

    def read_port(self, registers, port):
        return 0xBE if self.slash and port == 0x7FFE else 0xBF

    def write_port(self, registers, port, value, offset=0):
        pass


def main():
    # As on a 128K, the interrupt sends registers to the sound chip.
    ay = sys.argv[-1] == "ay" and sys.argv.pop()
    top = 2 if sys.argv[-1] == "top" and sys.argv.pop() else 0     # steps left before they are drawn there
    sym = read_symbols(sys.argv[1])
    sprites = sys.argv[3:4] == ["sprites"]
    rows = [] if sprites else [int(a) for a in sys.argv[3:]] or [0, 7, 13]
    sim = from_snapshot(CMIOSimulator, Snapshot.get(sys.argv[2]))
    tracer = Tracer()
    sim.set_tracer(tracer)
    r, mem = sim.registers, sim.memory
    if ay:
        while r[PC] != sym["loaded"]:
            sim.run(r[PC])
        mem[sym["has_ay"]] = 1
        mem[sym["LV_TUNE"]] = 0                 # there is no bank to read it from here
    to_main_loop(sim, sym)
    loops = 0
    # With sprites, go on until the weapon is out and both caches are full.
    while r[PC] != sym["render"] or (sprites and not mem[sym["weapon"] + 5]) or top:
        # step over the wait for an interrupt by hand
        pc = r[PC]
        if pc == sym["main_loop"]:
            r[PC] = pc + 3
            loops += 1
            tracer.slash = sprites and loops > 2    # a key held as the level starts is ignored
            assert loops < 50, "the weapon never came out"
            if top and mem[sym["weapon"] + 5]:      # neither moves during a swing. The next picture is already decided
                mem[sym["player"] + 2], mem[sym["weapon"] + 2] = 256 - 9, 256 - 4
                top -= 1
        else:
            sim.run(pc)
    start_r, start_m = list(r), list(mem)
    guarded = []
    # The engine leaves two bytes free before each stored enemy frame for interrupts to use.
    spare = [v - n for name, v in sym.items() if re.fullmatch(r"enemy\d+_f\d+[lr]\d", name) for n in (1, 2)]
    if sprites:
        cache = sym["CACHE_SIZE"]
        guarded = [(sym["LEVEL_INFO"], sym["end"]), (sym["SHARED"], 0x10000), (sym["player_cache"] + 5, sym["player_cache"] + cache),
                   (sym["weapon_cache"] + 5, sym["weapon_cache"] + cache)]

    def draw(interrupt_at):
        r[:], mem[:] = start_r, start_m
        n = 0
        in_sprites = []
        while r[PC] != sym["render_end"]:
            pc = r[PC]
            if interrupt_at < 0 and sprites and sym["sprite_hook"] <= pc < sym["draw_routines"]:
                in_sprites.append(n)
            sim.run(pc)
            if n == interrupt_at:
                r[IFF] = 1
                assert sim.accept_interrupt(r, mem, pc), "interrupt was not accepted"
            n += 1
        attrs = [mem[0x5800 + i] for i in range(14 * 32)]
        pixels = [mem[0x4000 + a] for a in range(0x1800) if LEFT <= a & 31 < RIGHT]
        for address in spare:
            mem[address] = 0
        data = [mem[a:b] for a, b in guarded]
        return (attrs, pixels, data), n, in_sprites

    want = draw(-1)
    if sprites:
        part, parts = map(int, sys.argv[4].split("/"))
        positions = want[2][part - 1::parts]
    else:
        per_row = want[1] // 14
        positions = [n for row in rows for n in range(row * per_row, (row + 1) * per_row)]
    bad = [n for n in positions if draw(n)[0] != want[0]]
    total, rows = len(positions), rows or "sprites"
    print(f"{total} interrupt positions in {rows}: {len(bad)} damaged the picture" + (f", first {bad[:5]}" if bad else ""))
    return bool(bad)


if __name__ == "__main__":
    sys.exit(main())
