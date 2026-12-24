"""Writes the demo's tunes, samples/music/title.ym, level.ym and caves.ym. They are original.

A tune is a list of bars: a chord, and a melody of (note, length in sixteenths). The sound chip plays the
melody on A, broken chords on B, and bass and drums on C, which is the channel effects take over."""
import os
import struct

CLOCK = 1773400
NAMES = {n: i for i, n in enumerate(["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"])}
CHORDS = {"Dm": "D F A", "C": "C E G", "Bb": "A# D F", "A": "A C# E", "Gm": "G A# D", "F": "F A C", "Am": "A C E", "Em": "E G B", "G": "G B D"}


def midi(note):
    return NAMES[note[:-1]] + 12 * (int(note[-1]) + 1)


def period(note, bend=0.0):
    return round(CLOCK / 16 / (440 * 2 ** ((note + bend - 69) / 12)))


def play(bars, speed, bass, drums, arp):
    """bass: which sixteenths sound, drums: k(ick), s(nare), h(at) or a dot, arp: sixteenths for each broken chord note"""
    frames = []
    melody = []
    for _, tune in bars:
        assert sum(n for _, n in tune) == 16, tune
        for note, length in tune:
            melody += [(note, i, length * speed) for i in range(length * speed)]
    for f in range(len(bars) * 16 * speed):
        chord = [midi(n + "4") for n in CHORDS[bars[f // (16 * speed)][0]].split()]
        sixteenth, tick = f // speed % 16, f % speed
        r = [0] * 14
        r[7], r[13] = 0b111000, 0xFF
        note, age, length = melody[f]
        if note != "-":
            bend = 0.12 * [0, 1, 2, 1, 0, -1, -2, -1][age // 2 % 8] / 2 if age > 12 else 0
            p = period(midi(note), bend)
            r[0], r[1] = p & 255, p >> 8
            r[8] = max(9, 14 - age // 3) if age < length - 2 else 5
        p = period(chord[sixteenth // arp % 3])
        r[2], r[3] = p & 255, p >> 8
        r[9] = max(5, 10 - f % (arp * speed) // 2)
        root = chord[0] - 24 if chord[0] - 24 >= 36 else chord[0] - 12
        if bass[sixteenth] != ".":
            p = period(root + (12 if bass[sixteenth] == "o" else 0))
            r[4], r[5], r[10] = p & 255, p >> 8, 12 - tick // 2
        hit = drums[sixteenth]
        if hit != "." and tick < (2 if hit == "h" else 3):
            r[6] = {"k": 28, "s": 10, "h": 2}[hit]
            r[7] &= ~0b100000
            r[10] = 14 - 2 * tick if hit != "h" else 8 - 2 * tick
            if hit == "k":
                p = 700 + 500 * tick
                r[4], r[5] = p & 255, p >> 8
        frames.append(r)
    return frames


def save(path, name, frames, loop=0):
    data = bytes(f[r] if r < 14 else 0 for r in range(16) for f in frames)
    head = b"YM6!LeOnArD!" + struct.pack(">IIHIHIH", len(frames), 1, 0, CLOCK, 50, loop, 0)
    with open(path, "wb") as file:
        file.write(head + name.encode() + b"\0Spectrum Studio\0Made by tools/make_demo_music.py\0" + data + b"End!")
    print(f"{path}: {len(frames)} frames, {len(frames) / 50:.0f} seconds")


def notes(text):
    return [(n.split(":")[0], int(n.split(":")[1])) for n in text.split()]


TITLE = [("Dm", "D5:6 A4:2 D5:4 E5:4"), ("Dm", "F5:6 E5:2 D5:8"), ("Bb", "D5:6 A#4:2 D5:4 F5:4"), ("C", "E5:6 D5:2 C5:8"),
         ("Dm", "D5:6 A4:2 D5:4 F5:4"), ("Gm", "G5:6 F5:2 D5:8"), ("A", "E5:4 C#5:4 E5:4 A5:4"), ("Dm", "D5:12 -:4"),
         ("F", "A5:6 G5:2 F5:4 C5:4"), ("C", "G5:6 F5:2 E5:8"), ("Gm", "A#5:6 A5:2 G5:4 D5:4"), ("Dm", "A5:6 G5:2 F5:8"),
         ("Bb", "D5:4 F5:4 A#5:4 A5:4"), ("Gm", "G5:6 A5:2 G5:4 F5:4"), ("A", "E5:4 F5:4 E5:4 C#5:4"), ("Dm", "D5:12 -:4")]
LEVEL_A = [("Am", "A4:3 C5:3 E5:2 D5:4 C5:4"), ("Am", "A4:3 C5:3 D5:2 E5:8"), ("G", "G4:3 B4:3 D5:2 C5:4 B4:4"), ("Am", "A4:12 -:4"),
           ("Am", "A4:3 C5:3 E5:2 G5:4 E5:4"), ("F", "F5:3 E5:3 C5:2 A4:8"), ("G", "B4:4 D5:4 G5:4 D5:4"), ("Am", "E5:12 -:4")]
LEVEL_B = [("F", "C5:6 A4:2 C5:4 F5:4"), ("G", "D5:6 B4:2 D5:4 G5:4"), ("Em", "E5:6 B4:2 E5:4 G5:4"), ("Am", "A5:8 E5:8"),
           ("F", "A5:4 G5:2 F5:2 E5:4 C5:4"), ("G", "G5:4 F5:2 E5:2 D5:4 B4:4"), ("Em", "E5:4 D5:4 B4:4 G4:4"), ("Am", "A4:12 -:4")]
CAVES = [("Dm", "D4:6 -:2 A4:4 G#4:4"), ("Dm", "A4:12 -:4"), ("Bb", "A#4:6 A4:2 F4:8"), ("A", "E4:6 F4:2 E4:4 C#4:4"),
         ("Dm", "D4:6 -:2 F4:4 A4:4"), ("Gm", "D5:6 A#4:2 G4:8"), ("A", "A4:4 G4:4 E4:4 C#4:4"), ("Dm", "D4:12 -:4")]

if __name__ == "__main__":
    folder = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "samples", "music")
    ready = lambda bars: [(c, notes(t)) for c, t in bars]
    save(os.path.normpath(os.path.join(folder, "title.ym")), "The Broken Road",
         play(ready(TITLE), 6, "x..xx...x..xx.o.", "k.h.s.h.k.k.s.h.", 2))
    intro = play(ready([("Am", "-:16"), ("Am", "-:16")]), 6, "x.x.x.x.x.x.x.xo", "k...s...k...s.ss", 2)
    save(os.path.normpath(os.path.join(folder, "level.ym")), "Into the Ruins",
         intro + play(ready(LEVEL_A + LEVEL_A + LEVEL_B), 6, "x.xox.x.x.xox.o.", "k.h.s.hhk.h.s.h.", 1), loop=len(intro))
    save(os.path.normpath(os.path.join(folder, "caves.ym")), "Under the Hill",
         play(ready(CAVES), 8, "x.......x.....o.", "k...h...h..kh...", 4))
