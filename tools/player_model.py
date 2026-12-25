"""The rules of the game, written independently of the Z80 code, and a route finder.

Positions are the top left of a sprite, and y is below 0 when a jump goes over the top of the map. The player's body is x+6 to x+17 and the feet are line y+23.
Everything here is worked out from the project file, never from compiled data.
"""
import heapq

from zx import read_levels

R, L, SLASH, UP, DOWN = 1, 2, 4, 8, 16
SOLID, PLATFORM, LADDER, HAZARD, ROPE, EXIT, CRUMBLE = 1, 2, 4, 8, 16, 32, 64
NAMES = {"None": 0, "Solid": SOLID, "Platform": PLATFORM, "Ladder": LADDER, "Hazard": HAZARD, "Rope": ROPE,
         "Exit": EXIT, "Crumble": CRUMBLE | PLATFORM}
GROUND, AIR, CLIMB, SLASHING, RIDING = range(5)
PLAYING, DYING, COMPLETE, GAME_OVER = range(4)
SOUNDS = ["", "Jump", "Slash", "Crumble", "HitEnemy", "Pickup", "BeatEnemy", "Hurt", "LoseLife", "Complete", "GameOver"]
RISE = [6, 6, 5, 5, 4, 4, 3, 3, 2, 2, 1, 1, 0]
DROP = [0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6]
ARC = [-d for d in RISE] + DROP
FALL = len(RISE)
HOP = [0, 6, 11, 15, 18, 20, 21, 21, 20, 18, 15, 11, 6, 0]
WAVE = [0, 2, 3, 4, 6, 7, 7, 8, 8, 8, 7, 7, 6, 4, 3, 2]
WAVE += [-w for w in WAVE]
BODY = (6, 12, 17)
SAFE, DYING_TIME, HIT_TIME, CRUMBLE_TIME = 40, 30, 16, 12
MESSAGE_TIME = 20               # before Space leaves a message
PAUSE = MESSAGE_TIME + 4        # how long the games played here wait
# A boss walks, winds up, and throws a shot part of the way through its attack.
CALM_WALK, ANGRY_WALK, ATTACK, THROW, BOSS_DYING, SHOT_SPEED = 50, 26, 24, 12, 50, 4


class Kind:
    """A sprite: its animations as [(frame, steps)] and its boxes."""

    def __init__(self, data):
        self.width, self.height, self.role = data["width"], data["height"], data["role"]
        self.dx, self.dy = data["offsetX"], data["offsetY"]
        steps = lambda text: [tuple(map(int, s.split("x"))) for s in text.split()]
        self.animations = {a["name"]: steps(a["steps"]) or [(0, 4)] for a in data["animations"]}
        self.bodies = [f["hurtbox"] or self.ink(f["pixels"]) for f in data["frames"]]
        self.attacks = [f["hitbox"] or (b if self.role in ("Enemy", "Boss", "Shot") else None) for f, b in zip(data["frames"], self.bodies)]
        foe = data.get("enemy") or {}
        self.does, self.health = foe.get("behaviour", "Patrol"), foe.get("health", 1)
        self.damage, self.points = foe.get("damage", 1), foe.get("points", 100)

    @staticmethod
    def ink(rows):
        found = [(x, y) for y, row in enumerate(rows) for x, p in enumerate(row) if p == "#"]
        if not found:
            return None
        xs, ys = zip(*found)
        return [min(xs), min(ys), max(xs) - min(xs) + 1, max(ys) - min(ys) + 1]

    def animation(self, name):
        return self.animations.get(name) or [(0, 4)]

    def box(self, boxes, frame, x, y, facing):
        """(left, top, right, bottom) in the level, or None."""
        if not boxes[frame] or not boxes[frame][2]:
            return None
        bx, by, w, h = boxes[frame]
        if facing:
            bx = self.width - bx - w
        return x + bx, y + by, x + bx + w, y + by + h


def overlap(a, b):
    return a and b and a[0] < b[2] and b[0] < a[2] and a[1] < b[3] and b[1] < a[3]


class Foe:
    __slots__ = ("spawn", "x", "y", "facing", "at", "left", "phase", "blink", "health", "anim", "hidden")

    def copy(self):
        f = Foe.__new__(Foe)
        for n in Foe.__slots__:
            setattr(f, n, getattr(self, n))
        return f


class State:
    __slots__ = ("x", "y", "facing", "mode", "arc", "keys", "anim", "at", "left", "weapon", "camera", "steps", "foes", "status",
                 "next", "gone", "crumbling", "doing", "timer", "health", "armour", "power", "safe", "lives", "score", "rope", "hurt", "sound", "level")

    def copy(self):
        s = State.__new__(State)
        for n in State.__slots__:
            setattr(s, n, getattr(self, n))
        s.foes = [f and f.copy() for f in self.foes]
        return s


class Level:
    """One level's rules. Levels know which comes next, and a state knows which level it is in,
    so any of them can step any state."""

    def __init__(self, data, number=0):
        self.number, self.first, self.next = number, self, None
        self.flags = [sum(NAMES[n.strip()] for n in t["flags"].split(",")) for t in data["tiles"]]
        self.pickups = [t.get("pickup") for t in data["tiles"]]
        self.tiles = [[int(r[i:i + 2], 16) for i in range(0, len(r), 2)] for r in data["map"]]
        self.cells = [[self.flags[t] for t in row] for row in self.tiles]
        self.empty = next((i for i, t in enumerate(data["tiles"]) if not self.flags[i] and not self.pickups[i]
                           and not any("#" in row for row in t["pixels"])), 0)
        self.drawn = [("".join(t["pixels"]), (t["ink"], t["paper"], t["bright"])) for t in data["tiles"]]
        self.columns = len(self.cells[0])
        self.max_x = self.columns * 8 - 24
        self.max_camera = (self.columns - 26) * 8
        kinds = [Kind(s) for s in data["sprites"]]
        self.player = next(k for k in kinds if k.role == "Player")
        self.weapon = next((k for k in kinds if k.role == "Weapon"), None)
        column, row = data.get("start") or (3, 10)
        self.start_x, self.start_y = max(0, min(column * 8 - 8, self.max_x)), max(0, row * 8 - 16)
        self.spawns = []
        for e in data.get("enemies") or []:
            k = kinds[e["sprite"]]
            above, below = {"Fly": (8, 8), "Jump": (21, 0)}.get(k.does, (0, 0))
            x = max(0, min(e["column"] * 8 + 4 - k.width // 2, self.max_x))
            y = max(above, min(e["row"] * 8 + 8 - k.height, 112 - k.height - below))
            low = max(12 - k.width // 2 if k.does == "Swing" else 0, x - 8 * e["left"])
            self.spawns.append((k, x, y, low, min(self.max_x, x + 8 * e["right"])))
        # A boss has the level to itself: it is spawn 0, and what it throws is spawn 2.
        # (Spawn 1 is the engine's own business: it draws a boss in two halves.)
        self.boss = next((s for s in self.spawns if s[0].role == "Boss"), None)
        if self.boss:
            shot = next(k for k in kinds if k.role == "Shot")
            self.spawns = [self.boss, None, (shot, 0, 0, 0, self.max_x)]

    @staticmethod
    def read(path):
        """Every level of a project."""
        levels = [Level(data, n) for n, data in enumerate(read_levels(path))]
        for a, b in zip(levels, levels[1:]):
            a.next = b
        for level in levels:
            level.first = levels[0]
        return levels

    @property
    def start(self):
        return self.new_game()

    def look(self, left, right):
        """What makes a pair of tiles different from another: two copies of a tile are the same."""
        a, b = self.drawn[left], self.drawn[right]
        return a[0], b[0], b[1] if "#" not in a[0] else a[1], self.flags[left], self.pickups[left]

    def new_game(self):
        s = State()
        s.steps, s.lives, s.score, s.gone, s.sound, s.level = 0, 3, 0, frozenset(), 0, self
        self.begin(s)
        return s

    def follow(self, before):
        """Arrive from the level before, with what was found there."""
        s = self.new_game()
        s.lives, s.score, s.armour, s.power = before.lives, before.score, before.armour, before.power
        return s

    def begin(self, s):
        """Start the level again, keeping the score, lives and what has been picked up."""
        s.x, s.y, s.facing, s.mode, s.arc, s.keys = self.start_x, self.start_y, 0, GROUND, 0, 255
        s.gone = frozenset(c for c in s.gone if self.pickups[self.tiles[c[1]][c[0]]])
        s.crumbling, s.doing, s.timer, s.weapon, s.rope = ((0, None),) * 8, PLAYING, 0, None, 0
        s.health, s.armour, s.power, s.safe, s.hurt = 8, 0, 1, 0, False
        s.anim = None
        self.play(s, "idle")
        s.camera = self.camera(s.x)
        s.foes = [None] * min(3, len(self.spawns))
        s.status = ("asleep",) * len(self.spawns)
        s.next = -1
        if self.boss:
            self.meet_boss(s)
            return
        for _ in self.spawns:
            self.wake(s, True)

    def camera(self, x):
        return max(0, min(x - 88, self.max_camera))

    # --- the map
    def at(self, s, x, y):
        if not 0 <= y < 112:
            return 0
        c = x >> 3, y >> 3
        return 0 if c in s.gone else self.cells[c[1]][c[0]]

    def holds(self, s, x, line):
        for dx in BODY:
            f = self.at(s, x + dx, line)
            if f & (SOLID | PLATFORM) or f & LADDER and not self.at(s, x + dx, line - 1) & LADDER:
                return True
        return False

    def ladder(self, s, line):
        for dx in (8, 15):
            if self.at(s, s.x + dx, line) & (LADDER | ROPE):
                return (s.x + dx) // 8 * 8 - 8
        return None

    # --- animation
    def play(self, s, name):
        if s.anim != name:
            s.anim, s.at, s.left = name, 0, self.player.animation(name)[0][1]

    @staticmethod
    def tick(steps, at, left):
        """Returns the new (at, left, whether it wrapped round)."""
        if left > 1:
            return at, left - 1, False
        at += 1
        wrapped = at == len(steps)
        at = 0 if wrapped else at
        return at, steps[at][1], wrapped

    def animate(self, s):
        s.at, s.left, wrapped = self.tick(self.player.animation(s.anim), s.at, s.left)
        return wrapped

    # --- enemies
    @staticmethod
    def near(s, x):
        return -48 <= x - s.camera < 232

    def wake(self, s, even_in_view=False):
        n = s.next = (s.next + 1) % len(self.spawns)
        kind, x, y, low, high = self.spawns[n]
        if s.status[n] != "asleep" or not self.near(s, x) or not even_in_view and -24 < x - s.camera < 208 or None not in s.foes:
            return
        f = Foe()
        f.spawn, f.x, f.y, f.facing, f.at, f.phase, f.blink, f.health = n, x, y, int(high <= x), 0, 0, 0, kind.health
        f.anim, f.hidden = "walk", False
        f.left = kind.animation("walk")[0][1]
        s.foes[s.foes.index(None)] = f
        s.status = s.status[:n] + ("awake",) + s.status[n + 1:]

    @staticmethod
    def walk(f, low, high):
        end, step = (low, -2) if f.facing else (high, 2)
        if f.x != end:
            f.x += step
        elif low != high:
            f.facing ^= 1

    # --- the boss
    def meet_boss(self, s):
        for n in (0, 2):
            kind, x, y, low, high = self.spawns[n]
            f = Foe()
            f.spawn, f.x, f.y, f.facing, f.at, f.phase, f.blink, f.health = n, x, y, int(high <= x), 0, 0, 0, kind.health
            f.anim, f.hidden = "fly" if n else "walk", bool(n)
            f.left = kind.animation(f.anim)[0][1]
            s.foes[n] = f
        s.status = ("awake",) * 3

    def move_boss(self, s):
        boss, _, shot = s.foes
        if not boss.hidden:
            self.think(s, boss, shot)
        if not shot.hidden:
            shot.at, shot.left, _ = self.tick(self.spawns[2][0].animation("fly"), shot.at, shot.left)
            shot.x += -SHOT_SPEED if shot.facing else SHOT_SPEED
            shot.hidden = not 0 <= shot.x < self.max_x

    def think(self, s, boss, shot):
        kind, _, _, low, high = self.spawns[0]
        if boss.blink:
            boss.blink -= 1
            if not boss.blink and not boss.health:
                if s.mode != GROUND:
                    boss.blink = 1              # wait for the player to land
                else:
                    boss.hidden = True
                    if s.doing == PLAYING:
                        self.complete(s)
                    return
        if not boss.health:
            return
        boss.at, boss.left, _ = self.tick(kind.animation(boss.anim), boss.at, boss.left)
        if not 0 <= boss.x - s.camera < 208:
            return
        def pose(name):
            if boss.anim != name:
                boss.anim, boss.at, boss.left = name, 0, kind.animation(name)[0][1]
        if not boss.phase:
            pose("walk")
            boss.phase = ATTACK + (CALM_WALK if boss.health > kind.health // 2 else ANGRY_WALK)
        boss.phase -= 1
        if boss.phase == ATTACK:
            pose("attack")
        elif boss.phase == THROW:
            shot.phase ^= 1                     # low, then high, and so on
            shot.x, shot.y, shot.facing = boss.x + 4, boss.y + 24 + 16 * shot.phase, boss.facing
            shot.hidden = False
        elif boss.phase > ATTACK and s.steps % 2 == 0:
            self.walk(boss, low, high)
            boss.facing = int(s.x < boss.x)

    def complete(self, s):
        s.doing, s.timer = COMPLETE, MESSAGE_TIME
        self.hear(s, "Complete")

    def move_foes(self, s):
        if self.boss:
            return self.move_boss(s)
        for i, f in enumerate(s.foes):
            if not f:
                continue
            kind, x, y, low, high = self.spawns[f.spawn]
            if not self.near(s, f.x) and not self.near(s, x):
                s.foes[i] = None
                s.status = s.status[:f.spawn] + ("asleep",) + s.status[f.spawn + 1:]
                continue
            f.at, f.left, _ = self.tick(kind.animation("walk"), f.at, f.left)
            f.blink = max(0, f.blink - 1)
            if kind.does == "Swing":
                far = min(f.x - low, high - f.x) >= 16
                self.walk(f, low, high)
                if far:
                    self.walk(f, low, high)
                continue
            f.phase += 1
            if kind.does == "Fly":
                f.y = y - WAVE[f.phase // 2 % 32]
            elif kind.does == "Jump" and f.phase % 64 < len(HOP):
                f.y = y - HOP[f.phase % 64]
            if s.steps % 2 == 0:
                self.walk(f, low, high)

    def hand(self, f):
        kind = self.spawns[f.spawn][0]
        return f.x + kind.width // 2 - 12, f.y + kind.height - 8

    # --- the player
    def sideways(self, s, keys):
        if not keys & (L | R):
            return False
        s.facing = 0 if keys & R else 1
        nx, edge = (s.x + 2, 17) if keys & R else (s.x - 2, 6)
        if 0 <= nx <= self.max_x and not any(self.at(s, nx + edge, s.y + dy) & SOLID for dy in (2, 9, 16, 23)):
            s.x = nx
        return True

    def grab(self, s, line):
        x = self.ladder(s, line)
        if x is None:
            return False
        s.x, s.y, s.mode = x, s.y & ~1, CLIMB
        return True

    @staticmethod
    def hear(s, sound):
        s.sound = max(s.sound, SOUNDS.index(sound))

    def fly(self, s, arc):
        if arc == 0:
            self.hear(s, "Jump")
        s.mode, s.arc = AIR, arc
        self.pose(s, "jump")

    def pose(self, s, name):
        self.play(s, name)
        self.animate(s)

    def lose_life(self, s):
        if s.doing == PLAYING:
            s.doing, s.timer, s.health, s.weapon = DYING, DYING_TIME, 0, None
            s.lives -= 1
            self.hear(s, "LoseLife")

    def damage(self, s, amount):
        if s.safe or not amount:
            return
        s.safe, s.hurt = SAFE, True
        self.hear(s, "Hurt")
        if s.armour:
            s.armour -= 1
        else:
            s.health = max(0, s.health - amount)
            if not s.health:
                self.lose_life(s)

    def step(self, s, keys):
        """The state one step later. s is not changed."""
        if s.level is not self:
            return s.level.step(s, keys)
        s = s.copy()
        s.steps += 1
        s.hurt, s.sound = False, 0
        if any(t for t, _ in s.crumbling):
            s.gone |= {c for t, c in s.crumbling if t == 1}
            if any(t == 1 for t, _ in s.crumbling):
                self.hear(s, "Crumble")
            s.crumbling = tuple((t - 1, c) if t else (0, None) for t, c in s.crumbling)
        self.move_foes(s)
        if self.spawns and not self.boss:
            for _ in range(4):
                self.wake(s)
        if keys & UP:
            keys &= ~DOWN
        new, s.keys = keys & ~s.keys, keys
        if s.doing == PLAYING:
            s.safe = max(0, s.safe - 1)
            if self.act(s, keys, new):
                self.touch(s)
            if s.doing == PLAYING:
                self.fight(s)
        elif s.doing == DYING:
            s.timer -= 1
            if not s.timer:
                if s.lives:
                    self.begin(s)
                else:
                    s.doing, s.timer = GAME_OVER, MESSAGE_TIME
                    self.hear(s, "GameOver")
        elif new & SLASH and not s.timer:
            steps, s = s.steps, self.next.follow(s) if s.doing == COMPLETE and self.next else self.first.new_game()
            s.steps = steps
        else:
            s.timer = max(0, s.timer - 1)
            if s.doing == COMPLETE:
                self.pose(s, "idle")
        return s

    def act(self, s, keys, new):
        """Move. Returns whether what the player touches matters this step."""
        if s.mode == SLASHING:
            if s.weapon:
                x, y, facing, at, left = s.weapon
                at, left, over = self.tick(self.weapon.animation("slash"), at, left)
                s.weapon = None if over else (x, y, facing, at, left)
            if self.animate(s):
                s.mode, s.weapon = GROUND, None
                self.play(s, "idle")
            return False
        if s.mode == GROUND:
            if new & SLASH:
                s.mode = SLASHING
                self.hear(s, "Slash")
                self.play(s, "slash")
                if self.weapon:
                    k = self.weapon
                    dx = (24 - k.dx - k.width if s.facing else k.dx) & ~1
                    s.weapon = s.x + dx, s.y + k.dy, s.facing, 0, k.animation("slash")[0][1]
                return False
            if keys & UP and self.grab(s, s.y + 16):
                self.pose(s, "climb")
            elif new & UP:
                self.fly(s, 0)
            elif keys & DOWN and self.grab(s, s.y + 24):
                self.pose(s, "climb")
            else:
                name = "crouch" if keys & DOWN else "walk" if self.sideways(s, keys) else "idle"
                if self.holds(s, s.x, s.y + 24):
                    self.pose(s, name)
                else:
                    self.fly(s, FALL)
        elif s.mode == AIR:
            return self.in_air(s, keys)
        elif s.mode == RIDING:
            if new & UP:
                self.fly(s, 0)
            elif keys & DOWN:
                self.fly(s, FALL)
            else:
                s.facing = 1 if keys & L else 0 if keys & R else s.facing
                s.x, s.y = self.hand(s.foes[s.rope])
                self.play(s, "climb")
        elif keys & (L | R):
            self.sideways(s, keys)
            self.fly(s, FALL)
        elif keys & UP:
            if self.at(s, s.x + 12, s.y + 23) & (LADDER | ROPE):
                if s.y >= 2 and not self.at(s, s.x + 12, s.y - 2) & SOLID:
                    s.y -= 2
                    self.pose(s, "climb")
            elif self.holds(s, s.x, s.y + 24):
                s.mode = GROUND
                self.pose(s, "idle")
        elif keys & DOWN:
            below = self.at(s, s.x + 12, s.y + 24)
            if below & (LADDER | ROPE):
                s.y += 2
                self.pose(s, "climb")
            elif below & (SOLID | PLATFORM):
                s.mode = GROUND
                self.pose(s, "idle")
            else:
                self.fly(s, FALL)
        return True

    def in_air(self, s, keys):
        self.sideways(s, keys)
        if keys & UP and s.arc >= FALL:
            if self.grab(s, s.y + 16):
                self.pose(s, "climb")
                return True
            for i, f in enumerate(s.foes):
                if f and self.spawns[f.spawn][0].does == "Swing":
                    x, y = self.hand(f)
                    if abs(x - s.x) < 12 and abs(y - s.y) < 8:
                        s.x, s.y, s.mode, s.rope = x, y, RIDING, i
                        self.play(s, "climb")
                        return True
        dy = ARC[s.arc]
        s.arc = min(s.arc + 1, len(ARC) - 1)
        if dy < 0:
            if any(self.at(s, s.x + dx, s.y + dy) & SOLID for dx in BODY):
                s.y, s.arc = (s.y + dy) // 8 * 8 + 8, FALL
            else:
                s.y += dy
        else:
            edge = (s.y + 24 + dy) // 8 * 8
            if edge >= s.y + 24 and self.holds(s, s.x, edge):
                s.y, s.mode = edge - 24, GROUND
                self.pose(s, "idle")
                return True
            s.y += dy
            if s.y > 88:
                s.y = 88
                self.lose_life(s)
                return False
        self.pose(s, "jump")
        return True

    def touch(self, s):
        if s.mode == GROUND:
            for dx in BODY:
                c = (s.x + dx) >> 3, (s.y + 24) >> 3
                if self.at(s, s.x + dx, s.y + 24) & CRUMBLE and all(c != d for t, d in s.crumbling if t):
                    free = [i for i, (t, _) in enumerate(s.crumbling) if not t]
                    if free:
                        i = free[0]
                        s.crumbling = s.crumbling[:i] + ((CRUMBLE_TIME, c),) + s.crumbling[i + 1:]
        for dy in (4, 12, 20):
            for dx in (8, 15):
                c = (s.x + dx) >> 3, (s.y + dy) >> 3
                if c[1] >= 0 and c not in s.gone and self.pickups[self.tiles[c[1]][c[0]]]:
                    s.gone |= {c}
                    self.hear(s, "Pickup")
                    self.take(s, self.pickups[self.tiles[c[1]][c[0]]])
        feet = self.at(s, s.x + 8, s.y + 20) | self.at(s, s.x + 15, s.y + 20)
        if feet & EXIT:
            self.complete(s)
        elif feet & HAZARD:
            self.damage(s, 2)
        s.camera = self.camera(s.x)

    @staticmethod
    def take(s, what):
        if what == "Treasure":
            s.score += 500
        elif what == "Potion":
            s.health = min(8, s.health + 4)
        elif what == "Armour":
            s.armour = 4
        elif what == "Weapon":
            s.power = 2
        elif what == "Life":
            s.lives = min(9, s.lives + 1)

    def reach(self, s):
        """The box that hurts enemies now, if any."""
        if s.mode != SLASHING:
            return None
        if self.weapon:
            if not s.weapon:
                return None
            x, y, facing, at, _ = s.weapon
            return self.weapon.box(self.weapon.attacks, self.weapon.animation("slash")[at][0], x, y, facing)
        return self.player.box(self.player.attacks, self.player.animation(s.anim)[s.at][0], s.x, s.y, s.facing)

    def fight(self, s):
        def box(f, which):
            kind = self.spawns[f.spawn][0]
            return kind.box(getattr(kind, which), kind.animation(f.anim)[f.at][0], f.x, f.y, f.facing)
        reach = self.reach(s)
        for i, f in enumerate(s.foes):
            if reach and f and not f.hidden and not f.blink and self.spawns[f.spawn][0].does != "Swing" and overlap(reach, box(f, "bodies")):
                if self.boss:
                    self.hit_boss(s, f)
                    continue
                f.health -= s.power
                f.blink = HIT_TIME
                self.hear(s, "HitEnemy")
                if f.health <= 0:
                    self.hear(s, "BeatEnemy")
                    s.score += self.spawns[f.spawn][0].points
                    s.foes[i] = None
                    s.status = s.status[:f.spawn] + ("beaten",) + s.status[f.spawn + 1:]
        body = self.player.box(self.player.bodies, self.player.animation(s.anim)[s.at][0], s.x, s.y, s.facing)
        for f in s.foes:
            if f and not f.hidden and not s.safe and f.health and self.spawns[f.spawn][0].does != "Swing" and overlap(body, box(f, "attacks")):
                return self.damage(s, self.spawns[f.spawn][0].damage)

    def hit_boss(self, s, f):
        self.hear(s, "HitEnemy")
        if f.spawn:                             # a shot can be knocked away
            f.hidden = True
            return
        f.health, f.blink = max(0, f.health - s.power), HIT_TIME
        if not f.health:
            self.hear(s, "BeatEnemy")
            s.score += self.boss[0].points
            f.blink, s.foes[2].hidden = BOSS_DYING, True

    # --- finding a way through
    def beat_boss(self, start, hold=4, width=80, most=3000):
        """Keys that beat the boss without losing a life, or None: keeps the most promising games and tries every key in each."""
        def worth(s):
            boss = s.foes[0]                    # best fought from a sword's length away
            return -60 * boss.health + 45 * s.health + 30 * s.armour + 10 * (s.power > 1) - 0.3 * abs(abs(s.x - boss.x) - 22)
        games = [(start, None)]
        for _ in range(0, most, hold):
            found = {}
            for s, path in games:
                for keys in (0, R, L, R | UP, L | UP, UP, DOWN, SLASH):
                    n, steps = s, 0
                    while steps < hold and n.doing == PLAYING:
                        n, steps = self.step(n, keys), steps + 1
                    if n.doing == DYING:
                        continue
                    then = keys, steps, path
                    if n.doing == COMPLETE:
                        out = []
                        while then:
                            held, count, then = then
                            out[:0] = [held] * count
                        return out
                    boss, _, shot = n.foes
                    k = (n.x // 4, n.y // 4, n.mode, n.health, n.armour, n.keys & (UP | SLASH), n.facing, boss.health, boss.x // 4, boss.phase // 4, shot.hidden)
                    if k not in found or worth(n) > worth(found[k][0]):
                        found[k] = n, then
            games = sorted(found.values(), key=lambda g: -worth(g[0]))[:width]
            if not games:
                return None
        return None

    def solve(self, start=None, hold=4, most=400_000):
        """Keys for each step that reach the exit without losing a life, or None.
        Looks first where the exit is closest, so it is quick but not always the shortest way."""
        if self.boss:
            return self.beat_boss(start or self.start)
        exits = [c * 8 for row in self.cells for c, f in enumerate(row) if f & EXIT]
        if not exits:
            return None
        far = lambda s: min(abs(s.x + 12 - x) for x in exits) / 2
        first = start or self.start
        came, queue, tie = {self.key(first): None}, [(far(first), 0, 0, first)], 0
        while queue and len(came) < most:
            _, _, taken, s = heapq.heappop(queue)
            for keys in (R, R | UP, UP, L, L | UP, DOWN, 0):
                n, steps = s, 0
                while steps < hold and n.doing == PLAYING:
                    n, steps = self.step(n, keys), steps + 1
                k = self.key(n)
                if n.doing == DYING or k in came:
                    continue
                came[k] = self.key(s), keys, steps
                if n.doing == COMPLETE:
                    path = []
                    while came[k]:
                        k, held, count = came[k]
                        path[:0] = [held] * count
                    return path
                tie += 1
                # Being hurt costs as much as a second's walk.
                heapq.heappush(queue, (taken + steps + far(n) + 3 * (8 - n.health), tie, taken + steps, n))
        return None

    def key(self, s):
        ropes = tuple((f.x // 8, f.facing) for f in s.foes
                      if f and self.spawns[f.spawn][0].does == "Swing" and abs(f.x - s.x) < 100)
        return s.x, s.y, s.mode, s.arc if s.mode == AIR else 0, s.keys & UP, s.doing, len(s.gone), ropes

    def whole_game(self, fight=False):
        """Keys to win every level from this one on, ending on the last one's message."""
        s, keys = self.start, []
        while True:
            level = s.level
            if fight:
                more, s = level.fight_through(s)
            else:
                more = level.solve(s)
                for held in more or []:
                    s = level.step(s, held)
            keys += more or []
            if s.doing != COMPLETE:
                return None
            if not level.next:
                return keys
            for held in [0] * PAUSE + [SLASH]:
                s = level.step(s, held)
                keys.append(held)

    def fight_through(self, start=None):
        """Keys for a level: follow the route, but stop to fight whatever comes within reach."""
        s = start or self.start
        keys, route = [], self.solve(s)
        while route and s.doing == PLAYING:
            if self.worth_a_swing(s):
                for held in [0, SLASH] + [0] * 12:
                    s = self.step(s, held)
                    keys.append(held)
                if s.doing == PLAYING:
                    route = self.solve(s)
                continue
            held, route = route[0], route[1:]
            s = self.step(s, held)
            keys.append(held)
        return keys, s

    def worth_a_swing(self, s):
        if s.mode != GROUND or not self.weapon or self.boss:
            return False
        t = self.step(self.step(s, 0), SLASH)
        for _ in range(11):
            if t.doing != PLAYING or t.mode != SLASHING:
                return False
            if t.score > s.score or any(f and f.blink == HIT_TIME for f in t.foes):
                return True
            t = self.step(t, 0)
        return False
