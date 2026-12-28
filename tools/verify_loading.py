"""Loads a built game from good, damaged and badly wound tapes, and compares memory with what the studio packed.

usage: verify_loading.py FOLDER 48|128 SNAPSHOT [good|bad|picture]

FOLDER holds a build. SNAPSHOT is any one of the same machine, used only for its ROMs: all of its other memory
is filled with rubbish first. "picture" checks the title picture instead, on every title screen. A .z80 SNAPSHOT must then
have just loaded FOLDER's game from tape, and is checked too. The tape stands in for the ROM's loader (see Tape in zx.py)."""
import os
import random
import sys

from skoolkit.pagingtracer import Memory
from skoolkit.simulator import Simulator
from skoolkit.simutils import PC, SP, from_snapshot
from skoolkit.snapshot import Snapshot

from zx import Machine, Tape, read_prompt, read_symbols, screen_text, word

FOLDER, KIND, SNAPSHOT = sys.argv[1:4]
SYM = read_symbols(os.path.join(FOLDER, "game.sym"))
BLANK, PLAY, REWIND, ERROR, MUSIC = "", "PLAY THE TAPE", "REWIND AND PLAY THE TAPE", "TAPE ERROR. REWIND A BIT", "THEN MUSIC (SPACE SKIPS)"


def read(name):
    return list(open(os.path.join(FOLDER, name), "rb").read())


class Fail(Exception):
    pass


class BadTape(Tape):
    """A tape with faults, and a player who rewinds it when it ends and skips music that will not load."""

    def __init__(self, machine, rng=None, faults=0.0, spoil=()):
        super().__init__(os.path.join(FOLDER, "game.tap"), SYM)
        self.machine, self.rng, self.faults, self.spoil, self.tries, self.skipped = machine, rng, faults, spoil, 0, 0
        self.good = self.blocks

    def load(self, sim):
        self.tries += 1
        if self.tries > 3000:
            raise Fail(f"never finished loading; the screen says {self.prompts}")
        prompt, r = read_prompt(sim.memory), sim.registers
        if self.at == len(self.blocks) and prompt == MUSIC:         # SPACE: the ROM gives up without moving on
            self.machine.keys, self.skipped = "S", self.skipped + 1
            self.prompts.append(prompt)
            r[1] &= 0xFE
            r[PC] = word(sim.memory, r[12])
            r[12] += 2
            return
        self.machine.keys = ""
        if self.at == len(self.blocks):
            if not self.faults and prompt not in (REWIND, ERROR):
                raise Fail(f"the tape has ended and the screen says {prompt!r}")
            self.at = 0
        self.blocks = self.good[:]
        block, now = bytearray(self.good[self.at]), self.at
        if now in self.spoil:                                       # damaged the first time only
            block[len(block) // 2] ^= 0x10
            self.spoil = [n for n in self.spoil if n != now]
        elif self.rng and self.rng.random() < self.faults:
            fault = self.rng.randrange(3)
            if fault == 0:
                block[self.rng.randrange(len(block))] ^= 1 << self.rng.randrange(8)
            elif fault == 1:
                del block[self.rng.randrange(1, len(block)):]       # the sound drops out
            else:
                block[0] ^= 0xFF                                    # its start was missed
        self.blocks[now] = bytes(block)
        super().load(sim)


class Computer:
    def __init__(self, seed, **tape):
        sim = from_snapshot(Simulator, Snapshot.get(SNAPSHOT))
        self.sim, self.r, self.mem = sim, sim.registers, sim.memory
        if isinstance(self.mem, Memory) != (KIND == "128"):
            raise SystemExit(f"  FAIL {SNAPSHOT} is not from a {KIND}K")
        rng = random.Random(seed)
        self.machine = Machine(sim)
        if KIND == "128":
            self.mem.out7ffd(0x10)
            for bank in self.mem.banks:
                bank[:] = rng.choices(range(256), k=0x4000)
        for a in range(0x4000, 0x10000):
            self.mem[a] = rng.randrange(256)
        self.tape = BadTape(self.machine, rng, **tape)
        # As the tape's first part leaves things (that part is checked with real pulses elsewhere).
        for name, address in ("low.bin", SYM["EXTRA_CODE"]), ("code.bin", SYM["IM2_TABLE"]):
            for i, value in enumerate(read(name)):
                self.mem[address + i] = value
        first = next(i for i, b in enumerate(self.tape.good) if b[0] in (1, 0x60))
        if SYM["HAS_PLAYER"]:
            for i, value in enumerate(self.tape.good[3][1:-1]):
                self.mem[SYM["PAIRS"] + i] = value
        self.tape.at = first
        self.r[PC] = SYM["LOW_CODE"]
        self.until("loaded")

    def until(self, name):
        for _ in range(60_000_000):
            if self.r[PC] == SYM[name]:
                return
            if self.r[PC] == Tape.ENTRY:
                self.tape.load(self.sim)
            else:
                self.sim.run(self.r[PC])
        raise Fail(f"never reached {name}")

    def go_to(self, level):
        """Call need_level, as the game does between levels."""
        self.tape.prompts.clear()
        r = self.r
        r[SP] -= 2
        self.mem[r[SP]], self.mem[r[SP] + 1] = SYM["loaded"] & 255, SYM["loaded"] >> 8
        r[0], r[PC] = level, SYM["need_level"]
        self.until("loaded")

    def check(self, level):
        mem = self.mem
        if mem[SYM["level_here"]] != level:
            raise Fail(f"level {mem[SYM['level_here']] + 1} is in memory, not {level + 1}")
        parts = [("tiles", SYM["PAIRS"], read(f"level{level + 1}a.bin")), ("map", SYM["MAP"], read(f"level{level + 1}b.bin")),
                 ("interrupt table", SYM["IM2_TABLE"], [SYM["IM2_BYTE"]] * 257)]
        if SYM["HAS_PLAYER"]:
            parts.append(("player's sprites", SYM["SHARED"], read("shared.bin")))
        for what, start, want in parts:
            wrong = [i for i, value in enumerate(want) if mem[start + i] != value]
            if wrong:
                raise Fail(f"level {level + 1}'s {what}: {len(wrong)} of {len(want)} bytes are wrong, the first at {start + wrong[0]:04X}")

    def check_banks(self, missing=()):
        table = SYM["tune_table"]
        for i in range(SYM["TUNE_COUNT"]):
            at = table + 6 * i
            bank, address, length = self.mem[at + 1], word(self.mem, at + 2), word(self.mem, at + 4)
            if missing is None and not bank:
                continue                            # any may be missing, but none may be damaged
            if missing and i in missing:
                if bank:
                    raise Fail(f"tune {i + 1} should have been left out")
            elif not bank:
                raise Fail(f"tune {i + 1} was left out")
            elif list(self.mem.banks[bank & 7][address & 0x3FFF:][:length]) != read(f"tune{i + 1}.bin"):
                raise Fail(f"tune {i + 1} is damaged in its bank")


def expect(what, got, want):
    if got != want:
        raise Fail(f"{what}: the screen said {got}, should be {want}")


def good():
    levels, order = SYM["LEVEL_COUNT"], random.Random(3)
    c = Computer(1)
    c.check(SYM["FIRST_LEVEL"])
    if KIND == "128":
        c.check_banks()
    expect("at the start", c.tape.prompts, [BLANK, MUSIC] if KIND == "128" and SYM["TUNE_COUNT"] else [BLANK])
    here, visits = SYM["FIRST_LEVEL"], [*range(1, levels), 0, *(order.randrange(levels) for _ in range(12))]
    for level in visits:
        c.go_to(level)
        c.check(level)
        want = [] if KIND == "128" or level == here else [PLAY if level > here else REWIND]
        expect(f"level {here + 1} to {level + 1}", c.tape.prompts, want)
        here = level
    print(f"PASS {KIND}K: {len(visits) + 1} levels loaded, asking for the tape only when it is needed")
    if KIND == "128":
        blocks = c.tape.good
        tunes = [i for i, b in enumerate(blocks) if b[0] > 0x40 and b[0] <= 0x40 + SYM["TUNE_COUNT"] and i >= 4]
        for i, n in enumerate(tunes):
            c = Computer(2, spoil=[n])
            c.check(SYM["FIRST_LEVEL"])
            c.check_banks(missing=[i])
        print(f"PASS 128K: each of {len(tunes)} tunes can be damaged, and only that one is left out")
        spoil, prompts = [next(i for i, b in enumerate(blocks) if b[0] == 2)], [BLANK, ERROR]
        c = Computer(4, spoil=spoil)
    else:
        c, prompts = Computer(4), [PLAY, ERROR]
        if levels > 1:
            c.tape.spoil = [next(i for i, b in enumerate(c.tape.good) if b[0] == 4)]
            c.go_to(1)
    if levels > 1:
        c.check(SYM["FIRST_LEVEL"] if KIND == "128" else 1)
        expect("a damaged level", c.tape.prompts[:2], prompts)
        print(f"PASS {KIND}K: a damaged level says so, and loads once the tape is rewound")


def picture():
    """The picture shows while the first level loads and on the title screen, and again after each game if it was kept."""
    want, kept = read("picture.scr"), KIND == "128" or SYM["PICTURE_KEPT"]

    def look(c, when, message=False, damaged=False):
        """The whole screen, but for where the game prints over it."""
        text = {23: range(6, 26)} if message else {15: range(4, 28)} if damaged else {}
        over = {0x4000 + (row & 24) * 256 + (row & 7) * 32 + line * 256 + column for row in text for column in text[row] for line in range(8)}
        over |= {0x5800 + row * 32 + column for row in text for column in text[row]}
        wrong = [i for i, value in enumerate(want) if c.mem[0x4000 + i] != value and 0x4000 + i not in over]
        if wrong:
            raise Fail(f"{when}: {len(wrong)} bytes of the picture are wrong, the first at {0x4000 + wrong[0]:04X}")
        for row in text:
            if any(c.mem[0x5800 + row * 32 + column] != 0x47 for column in text[row]):
                raise Fail(f"{when}: the text on row {row} is not bright white on black")
        if message:
            expect(when, screen_text(c.mem, 23, 6, 20), "PRESS SPACE TO START")

    def title(c, when, shown=True):
        c.r[SP], c.r[PC] = SYM["stack_top"], SYM["title_screen"]
        c.until("show_title.release")
        if shown:
            look(c, when, message=SYM["PICTURE_MESSAGE"])
        else:
            expect(when, screen_text(c.mem, 12, 6, 20), "PRESS SPACE TO START")

    def games(c, how):
        title(c, f"{how}, the first title screen")
        for n in range(2):                  # as a game leaves the screen
            for a in range(0x4000, 0x5B00):
                c.mem[a] = c.tape.rng.randrange(256)
            title(c, f"{how}, title screen {n + 2}", kept)
        c.go_to(SYM["FIRST_LEVEL"])          # a 128K puts a copy of the picture over the tiles
        c.check(SYM["FIRST_LEVEL"])

    c = Computer(1)
    music = KIND == "128" and SYM["TUNE_COUNT"] > 0     # the message about it goes over the picture
    look(c, "while loading", damaged=music)
    if SNAPSHOT.endswith(".z80"):
        c.mem = from_snapshot(Simulator, Snapshot.get(SNAPSHOT)).memory
        look(c, "loading from real pulses", damaged=music)
        c.check(SYM["FIRST_LEVEL"])
        c = Computer(1)
    if SYM["HAS_PLAYER"]:
        games(c, "from tape")
        at = next(i for i, b in enumerate(c.tape.good) if b[0] == 0x60)
        for what, block in ("picture", at), ("first level", at + 1), ("first level's tiles", at + 2):
            c = Computer(2, spoil=[block])
            if ERROR not in c.tape.prompts:
                raise Fail(f"a damaged {what} was not noticed")
            c.check(SYM["FIRST_LEVEL"])
            # A 48K cannot get back what the message covered, unless it kept the picture.
            title(c, f"after a damaged {what}", kept or what == "picture")
        snapshot = Snapshot.get(os.path.join(FOLDER, "game128.sna" if KIND == "128" else "game.sna"))
        c.sim = from_snapshot(Simulator, snapshot)
        c.r, c.mem, c.machine = c.sim.registers, c.sim.memory, Machine(c.sim)
        games(c, "from a snapshot")
    print(f"PASS {KIND}K: the title picture shows while loading and {'on every title screen' if kept else 'until the first game'}")


def bad():
    """Random faults and a tape left anywhere. However long it takes, only a perfect level may be accepted."""
    loads = tries = 0
    for seed in range(12):
        c = Computer(seed, faults=0.3)
        try:
            c.check(SYM["FIRST_LEVEL"])
            if KIND == "128":
                c.check_banks(missing=None)
            for _ in range(8):
                level = c.tape.rng.randrange(SYM["LEVEL_COUNT"])
                c.tape.at = c.tape.rng.randrange(len(c.tape.good) + 1)
                c.go_to(level)
                c.check(level)
                loads += 1
        except Fail as e:
            raise Fail(f"tape {seed}: {e}")
        tries += c.tape.tries
    print(f"PASS {KIND}K: {loads + 12} levels loaded from {tries} blocks, three in ten of them faulty")


try:
    for run in {"good": [good], "bad": [bad], "picture": [picture]}.get("".join(sys.argv[4:]), [good, bad]):
        run()
except Fail as e:
    sys.exit(f"FAIL {e}")
