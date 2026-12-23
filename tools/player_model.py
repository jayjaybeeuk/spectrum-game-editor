"""The player's movement rules, written independently of the Z80 code, and a route finder.

Positions are the top left of the 24x24 sprite. The body is x+6 to x+17. Feet are line y+23.
"""
import json
from collections import deque, namedtuple

R, L, SLASH, UP, DOWN = 1, 2, 4, 8, 16
SOLID, PLATFORM, LADDER, HAZARD, ROPE, EXIT = 1, 2, 4, 8, 16, 32
NAMES = {"Solid": SOLID, "Platform": PLATFORM, "Ladder": LADDER, "Hazard": HAZARD, "Rope": ROPE, "Exit": EXIT, "None": 0}
GROUND, AIR, CLIMB, SLASHING = range(4)
RISE = [6, 6, 5, 5, 4, 4, 3, 3, 2, 2, 1, 1, 0]
DROP = [0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6]
ARC = [-d for d in RISE] + DROP
FALL = len(RISE)
BODY = (6, 12, 17)

State = namedtuple("State", "x y mode arc keys swing done lost")


class Level:
    def __init__(self, path):
        data = json.load(open(path))
        flags = [sum(NAMES[n.strip()] for n in t["flags"].split(",")) for t in data["tiles"]]
        self.cells = [[flags[int(r[i:i + 2], 16)] for i in range(0, len(r), 2)] for r in data["map"]]
        self.max_x = len(self.cells[0]) * 8 - 24
        column, row = data.get("start") or (3, 10)
        self.start = State(max(0, min(column * 8 - 8, self.max_x)), max(0, row * 8 - 16), GROUND, 0, 255, 0, False, False)
        player = next(s for s in data["sprites"] if s["role"] == "Player")
        slash = [a["steps"] for a in player["animations"] if a["name"] == "slash" and a["steps"]]
        self.swing = sum(int(s.split("x")[1]) for s in slash[0].split()) if slash else 4

    def at(self, x, y):
        return self.cells[y // 8][x // 8] if 0 <= y < 112 else 0

    def holds(self, x, line):
        """Can the player stand with their feet on top of this line?"""
        for dx in BODY:
            f = self.at(x + dx, line)
            if f & (SOLID | PLATFORM) or f & LADDER and not self.at(x + dx, line - 1) & LADDER:
                return True
        return False

    def ladder(self, x, line):
        for dx in (8, 15):
            if self.at(x + dx, line) & (LADDER | ROPE):
                return (x + dx) // 8 * 8 - 8
        return None

    def sideways(self, x, y, keys):
        if not keys & (L | R):
            return x
        nx, edge = (x + 2, 17) if keys & R else (x - 2, 6)
        if not 0 <= nx <= self.max_x or any(self.at(nx + edge, y + dy) & SOLID for dy in (2, 9, 16, 23)):
            return x
        return nx

    def step(self, s, keys):
        if keys & UP:
            keys &= ~DOWN
        new = keys & ~s.keys
        s = s._replace(keys=keys)
        if s.done:
            return s._replace(lost=bool(new & SLASH))
        x, y, mode, arc = s.x, s.y, s.mode, s.arc
        if mode == SLASHING:
            swing = s.swing - 1
            return s._replace(swing=swing, mode=SLASHING if swing else GROUND)
        if mode == GROUND:
            if new & SLASH:
                return s._replace(mode=SLASHING, swing=self.swing)
            grab = self.ladder(x, y + 16) if keys & UP else self.ladder(x, y + 24) if keys & DOWN else None
            if keys & UP and grab is not None:
                x, y, mode = grab, y & ~1, CLIMB
            elif new & UP:
                mode, arc = AIR, 0
            elif keys & DOWN and grab is not None:
                x, y, mode = grab, y & ~1, CLIMB
            else:
                if not keys & DOWN:
                    x = self.sideways(x, y, keys)
                if not self.holds(x, y + 24):
                    mode, arc = AIR, FALL
        elif mode == AIR:
            x = self.sideways(x, y, keys)
            grab = self.ladder(x, y + 16) if keys & UP and arc >= FALL else None
            if grab is not None:
                x, y, mode = grab, y & ~1, CLIMB
            else:
                dy = ARC[arc]
                arc = min(arc + 1, len(ARC) - 1)
                if dy < 0:
                    if y + dy < 0:
                        y, arc = 0, FALL
                    elif any(self.at(x + dx, y + dy) & SOLID for dx in BODY):
                        y, arc = (y + dy) // 8 * 8 + 8, FALL
                    else:
                        y += dy
                else:
                    edge = (y + 24 + dy) // 8 * 8
                    if edge >= y + 24 and self.holds(x, edge):
                        y, mode = edge - 24, GROUND
                    else:
                        y += dy
                        if y > 88:
                            return s._replace(x=x, y=y, mode=mode, arc=arc, lost=True)
        else:
            if keys & (L | R):
                x, mode, arc = self.sideways(x, y, keys), AIR, FALL
            elif keys & UP:
                if self.at(x + 12, y + 23) & (LADDER | ROPE):
                    if y >= 2 and not self.at(x + 12, y - 2) & SOLID:
                        y -= 2
                elif self.holds(x, y + 24):
                    mode = GROUND
            elif keys & DOWN:
                below = self.at(x + 12, y + 24)
                if below & (LADDER | ROPE):
                    y += 2
                elif below & (SOLID | PLATFORM):
                    mode = GROUND
                else:
                    mode, arc = AIR, FALL
        touch = self.at(x + 8, y + 20) | self.at(x + 15, y + 20)
        return s._replace(x=x, y=y, mode=mode, arc=arc, lost=bool(touch & HAZARD), done=bool(touch & EXIT) and not touch & HAZARD)

    def solve(self, hold=4):
        """Shortest list of keys, one per step, that reaches the exit. None if there is no way."""
        choices = (R, R | UP, UP, L, L | UP, DOWN, 0)
        first = self.start
        came, queue = {self.key(first): None}, deque([first])
        while queue:
            s = queue.popleft()
            for keys in choices:
                n, taken = s, 0
                while taken < hold and not (n.lost or n.done):
                    n, taken = self.step(n, keys), taken + 1
                if n.lost or self.key(n) in came:
                    continue
                came[self.key(n)] = (self.key(s), keys, taken)
                if n.done:
                    path, k = [], self.key(n)
                    while came[k]:
                        k, held, count = came[k]
                        path[:0] = [held] * count
                    return path
                queue.append(n)
        return None

    @staticmethod
    def key(s):
        return s.x, s.y, s.mode, s.arc if s.mode == AIR else 0, s.keys & UP, s.done
