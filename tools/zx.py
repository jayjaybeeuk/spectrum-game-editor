"""What the checkers share: keys, memory paging, the sound chip's ports and getting past the title screen."""
from skoolkit.pagingtracer import Memory
from skoolkit.simutils import PC


def read_symbols(path):
    return {n: int(v, 16) for n, _, v in (line.partition(": EQU ") for line in open(path)) if v}


class Machine:
    """Handles ports. Keys is a string holding any of O, P, Q, A and S for space."""
    keys = ""

    def __init__(self, sim):
        self.sim, self.selected, self.chip_writes, self.speaker = sim, 0, None, None
        sim.set_tracer(self)

    def read_port(self, registers, port):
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


def to_main_loop(sim, sym, limit=20_000_000):
    """Run the set-up code, but not the title screen, which waits for a key."""
    r = sim.registers
    while r[PC] != sym["main_loop"]:
        if r[PC] == sym.get("title_screen"):
            r[PC] = sym["title_done"]
        sim.run(r[PC])
        if r[25] > limit:
            raise SystemExit("  FAIL the engine never reached its main loop")
