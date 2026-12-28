"""Checks the high score table and the title screen that takes turns with it.

usage: verify_scores.py GAME.sym SNAPSHOT turns|table [SEED]

With JOYSTICK set, as zx.py explains, that joystick starts the games and enters the initials.

turns  the title screen and the table take turns, look right each time, and SPACE starts the game at any point
table  ends 25 games with all kinds of scores, types initials well and badly, and compares the screen with the rules below

SNAPSHOT is one taken at "loaded". The game's tape must be beside GAME.sym."""
import random
import sys

from skoolkit.simutils import PC, T

from verify_sound import Listener
from zx import TO_TITLE, screen_text

ROWS = {0xFE: "^ZXCV", 0xFD: "ASDFG", 0xFB: "QWERT", 0xF7: "12345", 0xEF: "09876", 0xDF: "POIUY", 0xBF: "\nLKJH", 0x7F: " $MNB"}
START = [("REX", 8000), ("AXE", 6000), ("ZOE", 5000), ("KIT", 4000), ("BOB", 3000), ("SAM", 2000), ("JOY", 1000), ("MUD", 500)]
TYPE = {21: "TYPE INITIALS, THEN ENTER", 23: "OR JOYSTICK: UP DOWN FIRE"}
TITLE, NAMES, LATEST, WHITE = 0x46, 0x45, 0x46, 0x47


def fail(text):
    sys.exit(f"FAIL {text}")


class Player:
    def __init__(self, symbols, snapshot):
        self.listener = Listener(symbols, snapshot)
        self.sym, self.r, self.mem, self.frame = self.listener.sym, self.listener.r, self.listener.mem, self.listener.frame_t
        self.held, self.stick, self.listener.machine.noisy = "", self.listener.machine.stick, self.frame
        self.port = self.listener.machine.read_port
        self.listener.machine.read_port = lambda registers, port: self.keyboard(port) & self.joystick(port) if port & 1 == 0 else self.joystick(port)
        self.listener.sim.set_tracer(self.listener.machine)

    def joystick(self, port):
        """Upper case in keys is the keyboard. Lower case is the joystick: o, p, q, a and s to fire."""
        self.listener.machine.keys = "".join(k.upper() for k in self.held if k.islower())
        return self.port(None, port) if port & 1 or self.stick else 0xFF

    def keyboard(self, port):
        down = 0
        for row, keys in ROWS.items():
            if not port >> 8 & ~row & 0xFF:
                down |= sum(1 << i for i, k in enumerate(keys) if k in self.held)
        return 0xBF & ~down

    def until(self, *names, seconds=30):
        """Run to one of these places and say which."""
        places, end, now = {self.sym[n]: n for n in names if n in self.sym}, self.r[T] + seconds * 50 * self.frame, self.r[T]
        self.listener.run(lambda pc: None, lambda: self.r[T] != now and self.r[PC] in places or self.r[T] > end)
        if self.r[PC] not in places:
            fail(f"never reached {' or '.join(names)}")
        return places[self.r[PC]]

    def hold(self, keys, frames):
        """Hold these keys for a while. Returns whether the game started."""
        self.held, end = keys, self.r[T] + frames * self.frame
        self.listener.run(lambda pc: None, lambda: self.r[T] >= end or self.r[PC] == self.sym["title_done"])
        return self.r[PC] == self.sym["title_done"]

    @property
    def fire(self):
        return "s" if self.stick else " "

    def screen(self):
        return bytes(self.mem[a] for a in range(0x4000, 0x5B00))

    def start(self, when):
        if not self.hold(self.fire, 40):
            fail(f"{'the joystick' if self.stick else 'SPACE'} does not start the game {when}")
        self.held = ""
        self.until("main_loop")

    def end_game(self, score):
        """As if the player had just left the last message with SPACE, which is still held."""
        for i in range(3):
            self.mem[self.sym["score"] + i] = int(f"{score // 10:06}"[4 - 2 * i:6 - 2 * i], 16)
        self.mem[self.sym["restart_due"]] = TO_TITLE
        self.held = self.fire


def look_at_table(player, table, latest, heading, footing, when):
    """Every cell of the table's page: its text, and its colour where there is any."""
    want = {2: (heading, TITLE)} | {row: (text, WHITE) for row, text in (footing if isinstance(footing, dict) else {22: footing}).items()}
    for i, (name, score) in enumerate(table):
        want[5 + 2 * i] = (f"{i + 1}  {name}  {score:07}", LATEST if i == latest else NAMES)
    for row in range(24):
        text, colour = want.get(row, ("", None))
        got = screen_text(player.mem, row, 0, 32)
        if got != text.center(32) and got != (" " + text).center(32) and got.strip() != text or len(got) - len(got.lstrip()) not in range(13) and text:
            fail(f"{when}: row {row} says {got!r}, should be {text!r}")
        if text and abs(len(got) - len(got.lstrip()) - (32 - len(text)) / 2) > 1:
            fail(f"{when}: row {row} is not in the middle")
        colours = {player.mem[0x5800 + row * 32 + c] for c in range(32)}
        if colour and colours != {colour}:
            fail(f"{when}: row {row} has colours {colours}, should be {colour}")


def turns(player):
    sym, frame = player.sym, player.frame
    chip = player.listener.is128
    player.until("show_title.release")
    player.until("show_title.page")
    first, stays = player.screen(), bool(sym["HAS_PICTURE"] and not sym["PICTURE_KEPT"] and not chip)
    footing = "PRESS SPACE TO START"
    if sym["HAS_PICTURE"]:
        if sym["PICTURE_MESSAGE"] and screen_text(player.mem, 23, 6, 20) != footing:
            fail("the picture has no message")
    elif screen_text(player.mem, 12, 6, 20) != footing or screen_text(player.mem, 18, 4, 24).strip() != "O P WALK     Q JUMP":
        fail("the title screen does not say how to play")
    times = []
    for n in range(1, 5):
        began = player.r[T]
        player.until("show_title.turn")
        times.append((player.r[T] - began) / frame / 50)
        player.until("show_title.page")
        if n % 2 and not stays:
            look_at_table(player, START, None, "HIGH SCORES", footing, f"turn {n}")
        elif player.screen() != first:
            fail(f"turn {n}: the title screen is not as it was")
    if min(times) < 7 or max(times) > 8.5:
        fail(f"the pages stay for {min(times):.1f} to {max(times):.1f} seconds")
    # SPACE at any time: just into a page, late in one, and while the next is being drawn.
    for turn, wait in (0, 3), (0, 300), (1, 3), (1, 300), (0, 399), (0, 405), (0, 420), (0, 440), (1, 405), (1, 430):
        player.start(f"{wait} frames into {'the table' if turn else 'the title'}")
        player.end_game(0)
        player.until("show_title.release")
        if player.hold(player.fire, 30):
            fail("the game starts with SPACE still held")
        if player.hold("", 5) or turn and (player.until("show_title.turn"), player.until("show_title.page")) is None:
            fail("the game started by itself")
        if player.hold("", wait):
            fail("the game started by itself")
    player.start("at the end")
    how = "the picture stays until the first game, and then they take turns" if stays else f"the title and the scores take turns, {min(times):.1f} seconds each"
    print(f"PASS {how}")


def type_initials(player, rng, first):
    """Type with some mistakes, and return what should be there."""
    name, count = ["-"] * 3, 0
    if player.hold(first, rng.randint(10, 30)) or player.hold("", 4):     # still held from the game
        fail("the game started instead of asking for initials")
    if player.stick:
        return push_initials(player, rng)
    keys = [rng.choice("ABCDEFGHIJKLMNOPQRSTUVWXYZ") for _ in range(rng.randint(0, 5))]
    for i in range(rng.randint(0, 4)):
        keys.insert(rng.randint(0, len(keys)), rng.choice(["^0", "^0", "^0", "7", " ", "$"]))
    last = ""
    for k in keys:
        if k == last or rng.random() < 0.5:
            player.hold("", 3)                      # let go
        elif len(last) == 1 and last not in "^$" and k not in ("^0", "$", "7"):
            player.hold(last + k, 3)                # or not quite, as quick typists do
        else:
            player.hold("", 3)
        player.hold(k, rng.randint(3, 40))
        last = k
        if k == "^0" and rng.random() < 0.5:
            player.hold(rng.choice("^0"), 3)        # they are not let go together
        if k == "^0":
            if count:
                count -= 1
                name[count] = "-"
        elif k.isalpha() and count < 3:
            name[count] = k
            count += 1
    player.hold("", 3)
    return "".join(name)


LETTERS = "-ABCDEFGHIJKLMNOPQRSTUVWXYZ"


def push_initials(player, rng):
    """Up and down change a letter, fire goes on to the next and left goes back."""
    name, count = ["-"] * 3, 0
    for _ in range(rng.randint(0, 25)):
        push = rng.choice("qqqaaasop") if count < 2 or name[2] != "-" else rng.choice("qqaaop")
        if push == "s" and (name[count] == "-" or count == 2):
            continue                                # that would finish: see the end
        for part, frames in ((push, rng.randint(3, 7)), ("", 14)):
            player.hold(part, frames)
        if push in "qa":
            name[count] = LETTERS[(LETTERS.index(name[count]) + (1 if push == "q" else -1)) % 27]
        elif push == "s":
            count += 1
        elif push == "o" and count:
            name[count] = "-"
            count -= 1
            name[count] = "-"
    player.hold("q", 85)                            # keeps turning while it is held
    player.hold("", 14)
    name[count] = LETTERS[(LETTERS.index(name[count]) + 10) % 27]
    player.at = count
    return "".join(name)


def games(player, seed):
    rng, table, placed = random.Random(seed), START[:], 0
    player.until("show_title.page")
    player.start("at first")
    scores = {0: 0, 1: 490, 2: 500, 3: 510, 4: 8000, 5: 8010, 21: 9999990, 22: 9999990, 23: 9999980}
    for n in range(25):
        score = scores[n] if n in scores else rng.choice([rng.choice(table)[1], rng.choice(table)[1] + 10, rng.randrange(1000) * 10])
        score = min(score, 9999990)
        place = sum(score <= s for _, s in table)
        what = f"game {n + 1}, scoring {score}"
        player.end_game(score)
        where = player.until("enter_score.typing", "show_title")
        if (where == "show_title") != (place == 8):
            fail(f"{what}: {'asks' if place == 8 else 'does not ask'} for initials")
        if place < 8:
            placed += 1
            table.insert(place, ("---", score))
            table.pop()
            look_at_table(player, table, place, "A NEW HIGH SCORE", TYPE, what)
            name = type_initials(player, rng, rng.choice("sqaop" if player.stick else [" ", " ", "P", "OQ", "\n", "0"]))
            table[place] = (name, score)
            look_at_table(player, table, place, "A NEW HIGH SCORE", TYPE, f"{what}, typed")
            if not player.stick:
                player.hold("\n", 5)
            for _ in range(name.index("-") + 1 - player.at if player.stick and "-" in name[player.at:] else 3 - player.at if player.stick else 0):
                player.hold("s", 4)                 # to the first blank, or past the third
                player.hold("", 4)
            player.held = ""
            if rng.random() < 0.5:
                began = player.r[T]
                player.until("show_title", seconds=5)
                if not 2.5 < (player.r[T] - began) / player.frame / 50 < 3.5:
                    fail(f"{what}: the new entry does not stay for a while")
            else:
                player.hold("", 5)
                player.held = player.fire           # do not wait, and do not start a game with the same press
                player.until("show_title", seconds=1)
        player.until("show_title.release")
        if player.hold(player.held, 20):
            fail(f"{what}: the game starts with SPACE still held")
        player.held = ""
        player.until("show_title.turn")
        player.until("show_title.page")
        if n < 5 or rng.random() < 0.5:
            look_at_table(player, table, place if place < 8 else None, "HIGH SCORES", "PRESS SPACE TO START", f"{what}, at the title")
        player.start(what)
    print(f"PASS 25 games, {placed} of them in the table, which ends with {', '.join(f'{a} {b}' for a, b in table)}")


if __name__ == "__main__":
    player = Player(*sys.argv[1:3])
    turns(player) if sys.argv[3] == "turns" else games(player, int((sys.argv[4:] or [1])[0]))
