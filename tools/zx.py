"""What the checkers share: project files, keys, memory paging, tapes, the sound chip's ports and getting past the title screen."""
import json
import os
import random
import re

from skoolkit.pagingtracer import Memory
from skoolkit.simutils import PC

NEXT_LEVEL, TO_TITLE = 2, 3


def read_levels(path):
    """One dictionary per level, with everything the levels share in each. Older files have one level."""
    data = json.load(open(path))
    if "levels" not in data:
        return [data | {"tune": data.get("levelTune")}]
    levels = data.pop("levels")
    tunes = data.pop("tunes", None) or []
    title = data["name"]
    return [data | level | {"name": level["name"].strip() or title, "title": title,
                            "tune": None if level.get("tune") is None else tunes[level["tune"]]} for level in levels]


class Symbols(dict):
    """The engine's symbols. Names in a level's own data differ from level to level: see of_level."""

    def of_level(self, number):
        prefix = f"L{number + 1}_"
        return Symbols(self | {n[len(prefix):]: v for n, v in self.items() if n.startswith(prefix)})


def read_symbols(path):
    symbols = Symbols({n: int(v, 16) for n, _, v in (line.partition(": EQU ") for line in open(path)) if v})
    return symbols.of_level(symbols["FIRST_LEVEL"])


def word(mem, address):
    return mem[address] + 256 * mem[address + 1]


def screen_text(mem, row, column, count):
    font = {tuple(mem[0x3C00 + c * 8 + i] for i in range(8)): chr(c) for c in range(32, 96)}
    return "".join(font.get(tuple(mem[0x4000 + (row & 24) * 256 + (row & 7) * 32 + column + i + 256 * line] for line in range(8)), "?")
                   for i in range(count))


def read_prompt(mem):
    """What the game says about the tape. A title picture shows there when it says nothing."""
    text = screen_text(mem, 15, 4, 24).strip()
    return "" if "?" in text else text


class Machine:
    """Handles ports. Keys is a string holding any of O, P, Q, A and S for space.
    With JOYSTICK set to kempston, sinclair1 or sinclair2 they are pushes on that joystick instead."""
    keys, stick = "", os.environ.get("JOYSTICK", "")
    STICKS = {"kempston": (0x1F, "POAQS"), "sinclair1": (0xEFFE, "SQAPO"), "sinclair2": (0xF7FE, "OPAQS")}  # lowest bit first
    noisy = None                        # the length of a frame, for a port with nothing there to have what the screen chip reads

    def __init__(self, sim):
        self.sim, self.selected, self.chip_writes, self.speaker = sim, 0, None, None
        sim.set_tracer(self)

    def read_port(self, registers, port):
        if self.stick:
            where, order = self.STICKS[self.stick]
            bits = sum(1 << i for i, k in enumerate(order) if k in self.keys)
            if port & 0xFF == 0x1F and where == 0x1F:
                return bits
            if port == where:
                return 0xBF & ~bits
        if port & 0xFF == 0x1F:
            quiet = not self.noisy or self.sim.registers[25] % self.noisy < 14000
            return 0xFF if quiet else random.choice((0x00, 0x07, 0x18, 0x45, 0x47, 0xFF))
        if self.stick:
            return 0xBF
        held = {0xDFFE: ("P" in self.keys) + 2 * ("O" in self.keys), 0x7FFE: "S" in self.keys,
                0xFBFE: "Q" in self.keys, 0xFDFE: "A" in self.keys}.get(port, 0)
        return 0xBF & ~int(held)

    def write_port(self, registers, port, value, offset=0):
        if port & 0x8002 == 0 and isinstance(self.sim.memory, Memory):
            self.sim.memory.out7ffd(value)
        elif port & 0xC002 == 0xC000:
            self.selected = value
        elif port & 0xC002 == 0x8000 and self.chip_writes is not None:
            self.chip_writes.append((self.selected, value))
        elif not port & 1 and self.speaker is not None:
            self.speaker.append((registers[25] + offset, registers[24], value))


class Tape:
    """Stands in for the ROM's tape loader and a player who does what the screen says.
    Loading from real pulses is checked elsewhere, with tap2sna."""
    ENTRY = 0x0562

    def __init__(self, path, sym):
        data, self.blocks, self.at, self.sym = open(path, "rb").read(), [], 0, sym
        while data:
            size = data[0] + 256 * data[1]
            self.blocks.append(data[2:2 + size])
            data = data[2 + size:]
        self.prompts, self.loads = [], 0

    def load(self, sim):
        """Do what the ROM would from ENTRY until it returns."""
        r, mem = sim.registers, sim.memory
        prompt = read_prompt(mem)
        if not self.prompts or self.prompts[-1] != prompt:
            self.prompts.append(prompt)
        if self.at == len(self.blocks):
            if "REWIND" not in prompt:
                raise SystemExit(f"  FAIL the tape has ended and the screen says {prompt!r}")
            self.at = 0
        block = self.blocks[self.at]
        self.at += 1
        start, length = r[8] * 256 + r[9], r[4] * 256 + r[5]
        good = False
        if block[0] == r[16]:                               # the flag wanted is in A'
            data = block[1:1 + length]
            for i, value in enumerate(data):
                mem[start + i] = value
            r[8], r[9] = start + len(data) >> 8 & 255, start + len(data) & 255
            check = 0
            for value in block:
                check ^= value
            good = len(block) == length + 2 and not check
            self.loads += good
        r[1] = r[1] & 0xFE | good
        r[PC] = word(mem, r[12])
        r[12] += 2


def pass_step(sim, sym, tape=None):
    """Run one instruction of the code between levels, without interrupts, the title screen or real tape."""
    r = sim.registers
    if r[PC] == sym.get("title_screen"):
        r[PC] = sym["title_done"]
    elif r[PC] == Tape.ENTRY and tape:
        tape.load(sim)
    elif sim.memory[r[PC]] == 0x76:
        r[PC] += 1
    else:
        sim.run(r[PC])


def to_main_loop(sim, sym, limit=20_000_000, tape=None):
    """Run the set-up code, but not the title screen, which waits for a key."""
    r = sim.registers
    limit += r[25]
    while r[PC] != sym["main_loop"]:
        pass_step(sim, sym, tape)
        if r[25] > limit:
            raise SystemExit("  FAIL the engine never reached its main loop")
