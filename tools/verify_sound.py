"""Listens to a built game and compares it with the project file.

usage: verify_sound.py PROJECT.json GAME.sym SNAPSHOT title [SECONDS]     the title tune, on the chip or the beeper
       verify_sound.py PROJECT.json GAME.sym SNAPSHOT start           the title waits for SPACE, then falls silent
       verify_sound.py PROJECT.json GAME.sym SNAPSHOT silent          the title still works if the music did not load
       verify_sound.py PROJECT.json GAME.sym SNAPSHOT game KEYS.txt       music and effects during play

SNAPSHOT is one taken at "loaded". What should be heard is worked out here from the project file and the rules
in player_model.py, not from compiled data."""
import base64
import math
import os
import sys
import zlib

from skoolkit.cmiosimulator import CMIOSimulator
from skoolkit.pagingtracer import Memory
from skoolkit.simutils import FRAME_DURATIONS, IFF, PC, T, from_snapshot
from skoolkit.snapshot import Snapshot

from player_model import COMPLETE, GAME_OVER, SOUNDS, Level
from zx import Machine, Tape, read_levels, read_symbols, to_main_loop

SILENCE = [0] * 7 + [0x3F] + [0] * 5
CLOCK = 1773400


class Tune:
    def __init__(self, data):
        raw = zlib.decompress(base64.b64decode(data["data"]), -15)
        self.frames, self.loop = [list(raw[i:i + 14]) for i in range(0, len(raw), 14)], data["loop"]

    def at(self, n):
        size = len(self.frames)
        return self.frames[n if n < size else self.loop + (n - size) % (size - self.loop)]


class Listener:
    def __init__(self, symbols, snapshot):
        self.sym = read_symbols(symbols)
        self.sim = from_snapshot(CMIOSimulator, Snapshot.get(snapshot))
        self.r, self.mem = self.sim.registers, self.sim.memory
        self.is128 = isinstance(self.mem, Memory)
        self.frame_t = FRAME_DURATIONS[self.is128]
        self.machine = Machine(self.sim)
        self.tape = Tape(os.path.join(os.path.dirname(symbols), "game.tap"), self.sym)

    def run(self, on_step, until):
        """Run with interrupts, skipping the time spent waiting for them."""
        r, frame_t, accept = self.r, self.frame_t, self.sim.accept_interrupt
        while not until():
            pc = r[PC]
            on_step(pc)
            if pc == Tape.ENTRY:
                self.tape.load(self.sim)
                continue
            if self.mem[pc] == 0x76 and r[T] % frame_t >= 32:
                r[T] += frame_t - r[T] % frame_t
            self.sim.run(pc)
            if r[IFF] and r[T] % frame_t < 32:
                accept(r, self.mem, pc)

    def frames(self, on_step, count):
        """The chip's registers after each interrupt has written them, with R13 only if it was written."""
        out, state = [], SILENCE[:]
        writes = self.machine.chip_writes = []

        def step(pc):
            if pc == self.sym["isr_done"]:
                envelope = 0xFF
                for register, value in writes:
                    if register == 13:
                        envelope = value
                    else:
                        state[register] = value
                out.append(state + [envelope])
                writes.clear()
            on_step(pc)
        self.run(step, lambda: len(out) >= count)
        return out


def compare(got, want, what):
    """The start of the sound may be a frame or two in. After that every frame must match."""
    start = next((i for i, f in enumerate(got) if f[:13] != SILENCE), None)
    first = next((i for i, f in enumerate(want) if f[:13] != SILENCE), None)
    if start is None or first is None:
        sys.exit(f"FAIL {what}: nothing was heard")
    if start - first not in range(5):
        sys.exit(f"FAIL {what}: began at frame {start}, should be about {first}")
    for i, (a, b) in enumerate(zip(got[start:], want[first:])):
        if a != b:
            sys.exit(f"FAIL {what}: frame {i} is {a}, should be {b}")
    print(f"PASS {what}: {len(got) - start} frames match")


def chip_title(listener, tune, seconds):
    sim, sym = listener.sim, listener.sym
    while listener.r[PC] != sym["title_screen"]:
        sim.run(listener.r[PC])
    count = int(seconds * 50) if seconds else len(tune.frames) * 2 - tune.loop + 100
    got = listener.frames(lambda pc: None, count)
    compare(got, [tune.at(n) for n in range(count)], "title music on the chip")


def start(listener, silent):
    """SPACE held since loading must not start the game. Letting go and pressing it again must."""
    r, sym, machine, frame_t = listener.r, listener.sym, listener.machine, listener.frame_t
    writes, state = [], SILENCE[:]
    machine.chip_writes = writes

    def play(keys, frames):
        machine.keys, end = keys, r[T] + frames * frame_t
        listener.run(lambda pc: None, lambda: r[PC] == sym["title_done"] or r[T] > end)
        heard = False
        for register, value in writes:
            if register < 13:
                state[register] = value
            heard |= register in (8, 9, 10) and value > 0
        writes.clear()
        return r[PC] == sym["title_done"], heard
    for keys, frames in ("S", 60), ("", 150), ("OPQA", 60):
        started, heard = play(keys, frames)
        if started:
            sys.exit(f"FAIL the game started with {keys or 'nothing'} held")
        if keys != "S" and heard != (listener.is128 and not silent):
            sys.exit("FAIL the chip plays when it should not" if heard else "FAIL the title is silent")
    if not play("S", 60)[0]:
        sys.exit("FAIL SPACE does not start the game")
    if listener.is128 and any(state[8:11]):
        sys.exit("FAIL the title music is still sounding")
    print("PASS the title waits for SPACE" + (", without music" if silent else ""))


def beeper_rows(tune):
    """Two notes at once from the tune: the lowest, and the loudest other one. A drum where noise starts."""
    rows, noisy = [], False
    for f in range(0, len(tune.frames), 2):
        r, notes, noise = tune.frames[f], [], False
        for c in range(3):
            volume = 12 if r[8 + c] & 16 else r[8 + c]
            noise |= not r[7] >> 3 + c & 1 and volume >= 8
            period = r[c * 2] + 256 * r[c * 2 + 1]
            if not r[7] >> c & 1 and volume >= 4 and period:
                note = round(69 + 12 * math.log2(CLOCK / 16 / period / 440))
                if 24 <= note <= 108:
                    notes.append((volume, note))
        low = min((n for _, n in notes), default=0)
        high = max((n for n in notes if n[1] != low), default=(0, 0))[1]
        if low >= 60 and not high:
            low, high = 0, low
        drum, noisy = noise and not noisy, noise
        frames = min(2, len(tune.frames) - f)
        if rows and not drum and f != tune.loop // 2 * 2 and rows[-1][:2] == [high, low] and rows[-1][2] + frames <= 62:
            rows[-1][2] += frames
        else:
            rows.append([high, low, frames, drum])
    return rows


def beeper_title(listener, tune, seconds):
    r, sym, frame_t = listener.r, listener.sym, listener.frame_t
    if "play_beeper_tune" not in sym:
        sys.exit("FAIL there is no 48K title tune")
    want, rows, limit = beeper_rows(tune), [], int((seconds or 18) * 50) * frame_t     # long enough for the page to turn twice
    speaker = listener.machine.speaker = []

    def step(pc):
        if pc == sym["play_beeper_tune.notes"]:
            rows.append([r[T], len(speaker)])
        elif pc == sym["play_beeper_tune.row"] and rows and len(rows[-1]) == 2:
            rows[-1] += r[T], len(speaker)
    listener.run(step, lambda: rows and len(rows[-1]) == 4 and r[T] - rows[0][0] > limit)
    pauses = [(t1 - t0) / frame_t for (_, _, t0, _), (t1, *_) in zip(rows, rows[1:])]
    if max(pauses) > 12:
        sys.exit(f"FAIL the tune stops for {max(pauses):.0f} frames")
    worst_pitch = worst_length = 0
    for n, (t0, i0, t1, i1) in enumerate(rows):
        high, low, frames, drum = want[n % len(want)]
        writes = speaker[i0:i1]
        if any(v & 0xEF for _, _, v in writes):
            sys.exit(f"FAIL row {n} changes the border")
        long = (t1 - t0) / (frames * frame_t)
        worst_length = max(worst_length, abs(long - 1))
        if frames < 6 or drum:              # too short to count its waves, or not a clean note
            continue
        for note, address in zip((high, low), sorted({pc for _, pc, _ in writes})):
            wave = [(t, v) for t, pc, v in writes if pc == address]
            rises = [t for (t, v), (_, u) in zip(wave[1:], wave) if v and not u]
            if not note:
                if rises:
                    sys.exit(f"FAIL row {n} plays a note where there is a rest")
                continue
            heard = 3500000 / ((rises[-1] - rises[0]) / (len(rises) - 1))
            off = 12 * math.log2(heard / (440 * 2 ** ((note - 69) / 12)))
            worst_pitch = max(worst_pitch, abs(off))
            if abs(off) > 0.35:
                sys.exit(f"FAIL row {n} plays {heard:.0f} Hz, {off:+.2f} semitones out")
    if worst_length > 0.06:
        sys.exit(f"FAIL a row is {worst_length:.0%} too long or short")
    print(f"PASS title music on the beeper: {len(rows)} rows, worst pitch {worst_pitch:.2f} semitones out, worst length {worst_length:.1%} out, longest pause {max(pauses):.1f} frames")


def game(project, listener, keys):
    levels = read_levels(sys.argv[1])
    effects = {n: [tuple(map(int, s.split(","))) for s in (project.get("effects") or {}).get(n, "").split()] for n in SOUNDS[1:]}
    sym, r = listener.sym, listener.r
    to_main_loop(listener.sim, sym)
    # What each step should sound like, in stretches between one level and the next
    s, playing, at, music, steps, stretches = Level.read(sys.argv[1])[listener.mem[sym["level_here"]]].start, 0, 0, 0, [], []
    for k in keys:
        before, s = s, s.level.step(s, k)
        if before.doing in (COMPLETE, GAME_OVER) and s.doing not in (COMPLETE, GAME_OVER):
            stretches.append((before.level.number, steps))
            playing, at, music, steps = 0, 0, 0, []
            continue
        if s.sound and s.sound >= playing:
            playing, at = s.sound, 0
        now = None
        if playing:
            steps_of = effects[SOUNDS[playing]]
            if at < len(steps_of):
                now, at = steps_of[at], at + 1
            else:
                playing = 0
        steps.append((now, None if s.doing in (COMPLETE, GAME_OVER) or not levels[s.level.number]["tune"] else music, SOUNDS[playing]))
        music += 2
    stretches.append((s.level.number, steps))
    count = [0]

    def step(pc):
        if pc == sym["main_loop"]:
            held = keys[min(count[0], len(keys) - 1)]
            listener.machine.keys = "".join(k for bit, k in enumerate("POSQA") if held >> bit & 1)
            count[0] += 1

    for n, (number, steps) in enumerate(stretches):
        if n:
            change_level(listener, step)
        if len(steps) > 8:                      # too short to hear
            what = f" on level {number + 1}" if len(levels) > 1 else ""
            hear(listener, levels[number]["tune"] and Tune(levels[number]["tune"]), steps, step, what)


def change_level(listener, step):
    """Go on to the next level, past the title if need be. The sound must stop on the way."""
    r, sym, volume, loud = listener.r, listener.sym, {}, []
    listener.run(step, lambda: r[PC] == sym["leave_level"])
    writes = listener.machine.chip_writes = []

    def watch(pc):
        if pc in (sym["title_screen"], sym["need_level"]):
            volume.update((register, value) for register, value in writes if register in (8, 9, 10))
            loud.append(any(volume.values()) or listener.is128 and len(volume) < 3)
        if pc == sym["title_screen"]:
            r[PC] = sym["title_done"]
    while r[PC] != sym["main_loop"]:
        watch(r[PC])
        now = r[T]
        listener.run(lambda pc: None, lambda: r[T] != now or r[PC] == sym["main_loop"])
    if any(loud):
        sys.exit("FAIL the sound goes on while the level changes")


def hear(listener, tune, steps, step, what):
    sym = listener.sym
    if listener.is128:
        want = []
        for now, at, _ in steps:
            for f in range(2):
                frame = tune.at(at + f)[:] if at is not None else SILENCE + [0xFF]
                if now:
                    tone, volume, noise = now
                    silent = not volume or not tone and not noise
                    tone, volume, noise = (0, 0, 0) if silent else now
                    frame[4], frame[5], frame[10] = tone & 255, tone >> 8, volume
                    frame[7] = frame[7] & 0b011011 | (0 if tone else 4) | (0 if noise else 32)
                    if noise:
                        frame[6] = noise
                want.append(frame)
        got = listener.frames(step, len(want))
        compare(got, want, f"music and {len({n for _, _, n in steps if n})} kinds of effect during play{what}")
        return
    # On a beeper: the right pitch, only between steps, and silence otherwise.
    speaker, marks = [], []
    listener.machine.speaker = speaker

    def mark(pc):
        if pc == sym["main_loop"]:
            marks.append(len(speaker))
        step(pc)
    listener.run(mark, lambda: len(marks) > len(steps) + 1 or listener.r[PC] == sym["leave_level"])
    marks.append(len(speaker))              # if the level is over, its last sound has just been made
    heard, shortest, worst = set(), 10 ** 9, 0
    for (now, _, name), i, j in zip(steps, marks[1:], marks[2:]):
        writes = speaker[i:j]
        silent = not now or not now[1] or not now[0] and not now[2]
        if silent != (not writes):
            sys.exit(f"FAIL {'a sound where there should be none' if silent else name + ' is missing'}")
        if silent:
            continue
        if any(v & 0xEF for _, _, v in writes) or writes[-1][2]:
            sys.exit(f"FAIL {name} changes the border or leaves the speaker on")
        heard.add(name)
        length = writes[-1][0] - writes[0][0]
        shortest = min(shortest, length)
        rises = [t for (t, _, v), (_, _, u) in zip(writes[1:], writes) if v and not u]
        if not now[2] and len(rises) > 3:
            hertz = 3500000 / ((rises[-1] - rises[0]) / (len(rises) - 1))
            off = abs(12 * math.log2(hertz / (CLOCK / 16 / now[0])))
            worst = max(worst, off)
            if off > 1:
                sys.exit(f"FAIL {name} plays {hertz:.0f} Hz, should be {CLOCK / 16 / now[0]:.0f}")
    print(f"PASS effects on the beeper{what}: {', '.join(sorted(heard))}; worst pitch {worst:.2f} semitones out, shortest burst {shortest} T")


def main():
    project, listener, what = read_levels(sys.argv[1])[0], Listener(*sys.argv[2:4]), sys.argv[4]
    if what in ("start", "silent"):
        start(listener, what == "silent")
    elif what == "title":
        seconds = float(sys.argv[5]) if len(sys.argv) > 5 else 0
        (chip_title if listener.is128 else beeper_title)(listener, Tune(project["titleTune"]), seconds)
    else:
        game(project, listener, [int(k) for k in open(sys.argv[5]).read().split()])


if __name__ == "__main__":
    main()
