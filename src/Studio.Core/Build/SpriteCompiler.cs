using System.Text;
using Studio.Core.Model;

namespace Studio.Core.Build;

/// <summary>The player and weapon, which stay in memory for the whole game.</summary>
public sealed record SharedSprites(DataBlock Data, string Assembly, IReadOnlyList<string> Messages)
{
    public int Size => Data.Size;
}

/// <summary>What a level needs besides its tiles and map: its settings, enemies and changes to the map.</summary>
public sealed record LevelSprites(DataBlock Data, IReadOnlyList<string> Messages)
{
    public int Size => Data.Size;
}

/// <summary>
/// Writes sprites as data. Each byte becomes a (mask, pixels) pair, and lines alternate
/// left-to-right and right-to-left so the engine never has to return to the start of a line.
///
/// Enemies are stored at all four shifts and both directions, because they move every step.
/// The player and weapon are stored unshifted; the engine shifts the current frame into a cache.
/// </summary>
public static class SpriteCompiler
{
    private const int CachedWidth = 24;

    /// <summary>The sprites that every level uses, at the very top of memory.</summary>
    public static SharedSprites CompileShared(GameProject project)
    {
        var size = At(0).Size;
        return At(0x10000 - size);

        SharedSprites At(int address)
        {
            var data = new DataBlock(address);
            var messages = new List<string>();
            Sprite? First(SpriteRole role)
            {
                var found = project.Sprites.Where(s => s.Role == role).ToList();
                if (found.Count > 1) messages.Add($"Only the first {role} sprite is used: '{found[0].Name}'");
                return found.FirstOrDefault();
            }
            var player = First(SpriteRole.Player);
            var weapon = player is null ? null : First(SpriteRole.Weapon);
            if (player is null && project.Sprites.Count > 0) messages.Add("There is no Player sprite, so no sprites are included");
            var text = new StringBuilder($"HAS_PLAYER EQU {(player is null ? 0 : 1)}\nHAS_WEAPON EQU {(weapon is null ? 0 : 1)}\nSHARED EQU {address}\n");
            if (player is not null)
            {
                if (weapon is not null && weapon.Frames.All(f => f.Hitbox is null))
                    messages.Add($"'{weapon.Name}' has no attack box on any frame, so it never hits anything");
                text.Append($"WEAPON_DX EQU {(weapon?.OffsetX ?? 0) & ~1}\nWEAPON_DX_LEFT EQU {(player.Width - (weapon?.OffsetX ?? 0) - (weapon?.Width ?? 0)) & ~1}\n");
                text.Append($"WEAPON_DY EQU {weapon?.OffsetY ?? 0}\n");
                WriteCached(data, "player", player, messages);
                if (weapon is not null)
                {
                    WriteCached(data, "weapon", weapon, messages);
                    var shown = weapon.Frames.Find(f => f.Hitbox is not null) ?? weapon.Frames[0];
                    data.Mark("weapon_icon"); // eight lines from the middle, for the status display
                    data.Bytes(Rows(weapon, shown, false, 0, 3).Skip((weapon.Height - 8) / 2).Take(8).SelectMany(r => r.Select(b => b.Pixels)));
                }
            }
            foreach (var (label, at) in data.Labels) text.Append($"{label} EQU {at}\n");
            return new SharedSprites(data, text.ToString(), messages);
        }
    }

    /// <summary>What a level's vanishing tiles add to its size.</summary>
    public static int ChangeBytes(CompiledLevel tiles) => 3 * (tiles.LeftRemoved.Count + tiles.RightRemoved.Count);

    /// <summary>Only the enemies that are placed in the level take up its memory.</summary>
    public static LevelSprites CompileLevel(GameProject project, GameLevel level, CompiledLevel tiles, int tune = 0)
    {
        var data = new DataBlock(EngineFormat.LevelInfoAddress);
        var messages = new List<string>();
        var player = project.Sprites.FirstOrDefault(s => s.Role == SpriteRole.Player);
        var enemies = player is null ? [] : level.Enemies;
        var at = new Dictionary<string, int>();
        foreach (var (name, size) in EngineFormat.LevelInfo)
        {
            at[name] = data.Here;
            data.Bytes(new byte[size]);
        }
        void Set(string name, int value) => data.SetWord(at[name], value);
        void SetByte(string name, int value) => data.SetWord(at[name], value & 255 | data.From(at[name] + 1, 1)[0] << 8);

        var right = level.Map.Columns * Tile.Size - CachedWidth;
        Set("START_X", Math.Clamp(Placement.X(level.Start, player?.Width ?? CachedWidth), 0, right));
        SetByte("START_Y", Math.Max(0, Placement.Y(level.Start, player?.Height ?? CachedWidth)));
        Set("MAX_PLAYER_X", right);
        Set("MAX_CAMERA_X", (level.Map.Columns - EngineFormat.WindowColumns) * Tile.Size);
        SetByte("SPAWNS", Spawns(project, level));
        SetByte("LEFT_CHANGES", tiles.LeftRemoved.Count);
        SetByte("RIGHT_CHANGES", tiles.RightRemoved.Count);
        SetByte("TUNE", tune);
        var name28 = EngineFormat.Printable(string.IsNullOrWhiteSpace(level.Name) ? project.Name : level.Name, GameLevel.MaxNameLength).PadRight(GameLevel.MaxNameLength);
        for (var i = 0; i < name28.Length; i += 2) data.SetWord(at["NAME"] + i, name28[i] | name28[i + 1] << 8);

        foreach (var (list, changes) in new[] { ("LEFT_LIST", tiles.LeftRemoved), ("RIGHT_LIST", tiles.RightRemoved) })
        {
            Set(list, data.Here);
            foreach (var change in changes) data.Bytes(change.From, change.To, (int)change.Pickup);
        }
        if (player is not null && BossOf(project, level) is { } big && project.Sprites.FindIndex(s => s.Role == SpriteRole.Shot) is >= 0 and var shot)
        {
            var (i, boss) = (big.Sprite, project.Sprites[big.Sprite]);
            if (project.Sprites.Count(s => s.Role == SpriteRole.Shot) > 1) messages.Add($"Only the first Shot sprite is used: '{project.Sprites[shot].Name}'");
            WriteShifted(data, $"enemy{i}", Half(boss, 1), messages);
            WriteShifted(data, $"enemy{i}t", Half(boss, 0), []);
            WriteShifted(data, $"enemy{shot}", project.Sprites[shot], messages);
            SetByte("BOSS", boss.Health);
            Set("BOSS_WALK", data[$"enemy{i}_walk"]);
            Set("BOSS_ATTACK", data[$"enemy{i}_attack"]);
            Set("SPAWN_LIST", data.Here);
            var (x, y) = (Math.Clamp(Placement.X(big.At, boss.Width), 0, right), Placement.Y(big.At, boss.Height));
            var (from, to) = (Math.Max(0, x - big.Left * 8), Math.Min(right, x + big.Right * 8));
            Spawn(data, $"enemy{i}", SpriteAnimation.Walk, (x, y + boss.Height / 2), (from, to), EngineFormat.BossBehaviour, boss);
            Spawn(data, $"enemy{i}t", SpriteAnimation.Walk, (x, y), (from, to), EngineFormat.BossBehaviour + 1, boss);
            Spawn(data, $"enemy{shot}", SpriteAnimation.Fly, (x, y), (0, right), EngineFormat.BossBehaviour + 2, project.Sprites[shot]);
            return new LevelSprites(data, messages);
        }
        foreach (var i in enemies.Select(e => e.Sprite).Distinct().Order()) WriteShifted(data, $"enemy{i}", project.Sprites[i], messages);
        Set("SPAWN_LIST", data.Here);
        foreach (var enemy in enemies) WriteSpawn(data, enemy, project.Sprites[enemy.Sprite], right);
        return new LevelSprites(data, messages);
    }

    public static EnemySpawn? BossOf(GameProject project, GameLevel level) =>
        level.Enemies.Find(e => project.Sprites[e.Sprite].Role == SpriteRole.Boss);

    /// <summary>How many things the engine has to wake: a boss is two halves and a shot.</summary>
    public static int Spawns(GameProject project, GameLevel level) =>
        !project.Sprites.Any(s => s.Role == SpriteRole.Player) ? 0
        : BossOf(project, level) is null ? level.Enemies.Count : EngineFormat.ActiveEnemies;

    /// <summary>The upper (0) or lower (1) half of a boss, with its share of the boxes and of the outline.</summary>
    private static Sprite Half(Sprite boss, int which)
    {
        const int height = Sprite.BossHeight / 2;
        var top = which * height;
        var half = new Sprite(boss.Width, height) { Name = boss.Name, Role = boss.Role, Outline = false };
        Box? Share(Box box)
        {
            var (from, to) = (Math.Max(box.Y, top), Math.Min(box.Y + box.Height, top + height));
            return from < to ? new Box(box.X, from - top, box.Width, to - from) : default(Box);
        }
        foreach (var frame in boss.Frames)
        {
            var part = new SpriteFrame(boss.Width, height) { Hurtbox = Share(Body(frame)), Hitbox = Share(Attack(boss, frame)) };
            for (var y = 0; y < height; y++)
                for (var x = 0; x < boss.Width; x++)
                    part[x, y] = frame[x, y + top] == SpritePixel.Ink ? SpritePixel.Ink
                        : frame.IsSolid(x, y + top, boss.Outline) ? SpritePixel.Paper : SpritePixel.Clear;
            half.Frames.Add(part);
        }
        half.Animations.AddRange(boss.Animations);
        return half;
    }

    private static void WriteCached(DataBlock data, string label, Sprite sprite, List<string> messages)
    {
        var table = new List<(int Address, int Height, int Top)>();
        foreach (var frame in sprite.Frames)
            foreach (var left in new[] { false, true })
            {
                var rows = Rows(sprite, frame, left, 0, CachedWidth / 8);
                var (top, height) = Crop(rows, 2); // the shifter works on pairs of lines
                table.Add((data.Here, height, top));
                data.Bytes(rows.Skip(top).Take(height).SelectMany(r => r.Select(b => b.Mask).Concat(r.Select(b => b.Pixels))));
            }
        data.Mark($"{label}_frames");
        foreach (var (address, height, top) in table)
        {
            data.Word(address);
            data.Bytes(height, top);
        }
        WriteAnimations(data, label, sprite, messages);
    }

    private static void WriteShifted(DataBlock data, string label, Sprite sprite, List<string> messages)
    {
        var table = new List<(int Address, int Count, int Height, int First, int Top)>();
        var written = new Dictionary<string, int>(); // frames that look the same share their data
        for (var f = 0; f < sprite.Frames.Count; f++)
            foreach (var left in new[] { false, true })
                for (var shift = 0; shift < EngineFormat.Shifts; shift++)
                {
                    var pixels = shift * EngineFormat.PixelsPerShift;
                    var width = sprite.Width / 8 + (shift == 0 ? 0 : 1);
                    var rows = Rows(sprite, sprite.Frames[f], left, pixels, width);
                    var (top, height) = Crop(rows, 1);
                    // Skip byte columns that are empty at this shift: they cost time to draw.
                    var used = Enumerable.Range(0, width).Where(c => rows.Any(r => r[c].Mask != 0xFF)).ToList();
                    var (first, count) = used.Count == 0 ? (0, 1) : (used[0], used[^1] - used[0] + 1);
                    byte[] bytes = [.. rows.Skip(top).Take(height).SelectMany((r, line) =>
                    {
                        var cells = r.Skip(first).Take(count);
                        return (line % 2 == 0 ? cells : cells.Reverse()).SelectMany(b => new[] { b.Mask, b.Pixels });
                    })];
                    var look = Convert.ToHexString(bytes);
                    if (!written.TryGetValue(look, out var address))
                    {
                        data.Word(0); // two spare bytes for the interrupt routine
                        written[look] = address = data.Here;
                        data.Bytes(bytes);
                    }
                    data.Labels[$"{label}_f{f}{(left ? "l" : "r")}{pixels}"] = address;
                    table.Add((address, count, height, first, top));
                }
        data.Mark($"{label}_frames");
        foreach (var (address, count, height, first, top) in table)
        {
            data.Word(address);
            data.Bytes(count, height, first, top, 0, 0);
        }
        WriteAnimations(data, label, sprite, messages);
    }

    private static void WriteAnimations(DataBlock data, string label, Sprite sprite, List<string> messages)
    {
        foreach (var name in SpriteAnimation.NamesFor(sprite.Role))
        {
            var steps = sprite.Animations.FirstOrDefault(a => a.Name == name)?.Steps;
            if (steps is not { Count: > 0 })
            {
                messages.Add($"'{sprite.Name}' has no '{name}' animation, so frame 1 is used");
                steps = [new AnimationStep(0, 4)];
            }
            data.Mark($"{label}_{name}");
            data.Bytes(steps.SelectMany(s => new[] { s.Frame, s.Duration }).Append(0xFF));
        }
        // Per frame, facing right then left: the body box, then the attack box, as x, y, width, height.
        data.Mark($"{label}_boxes");
        data.Bytes(sprite.Frames.SelectMany(f => new[] { false, true }.SelectMany(left => new[] { Body(f), Attack(sprite, f) }
            .Select(b => left ? b with { X = sprite.Width - b.X - b.Width } : b)))
            .SelectMany(b => new[] { b.X, b.Y, b.Width, b.Height }));
    }

    private static void WriteSpawn(DataBlock data, EnemySpawn enemy, Sprite sprite, int right)
    {
        var x = Math.Clamp(Placement.X(enemy.At, sprite.Width), 0, right);
        var (from, to) = (Math.Max(sprite.Behaviour == Behaviour.Swing ? CachedWidth / 2 - sprite.Width / 2 : 0, x - enemy.Left * 8), Math.Min(right, x + enemy.Right * 8));
        var (above, below) = Reach(sprite.Behaviour);
        var y = Math.Clamp(Placement.Y(enemy.At, sprite.Height), above, TileMap.Rows * Tile.Size - sprite.Height - below);
        var label = $"enemy{enemy.Sprite}";
        // A rope does no harm and scores nothing, so it says there where the player's 24x24 frame hangs.
        var (damage, points) = sprite.Behaviour == Behaviour.Swing
            ? (sprite.Width / 2 - CachedWidth / 2, sprite.Height - 8)
            : (sprite.Damage, Bcd(sprite.Points / 10));
        Spawn(data, label, SpriteAnimation.Walk, (x, y), (from, to), (int)sprite.Behaviour, sprite.Health, damage, points);
    }

    private static void Spawn(DataBlock data, string label, string animation, (int X, int Y) at, (int From, int To) ground, int behaviour, Sprite sprite) =>
        Spawn(data, label, animation, at, ground, behaviour, sprite.Health, sprite.Damage, Bcd(sprite.Points / 10));

    /// <summary>One enemy as the engine reads it when it wakes.</summary>
    private static void Spawn(DataBlock data, string label, string animation, (int X, int Y) at, (int From, int To) ground, int behaviour, int health, int damage, int points)
    {
        data.Word(at.X);
        // Facing right makes an enemy move right first, so one that cannot must face left.
        data.Bytes(at.Y, ground.To > at.X ? 0 : 1);
        foreach (var value in new[] { data[$"{label}_frames"], data[$"{label}_{animation}"], ground.From, ground.To }) data.Word(value);
        data.Bytes(behaviour, health, damage, points);
        data.Word(data[$"{label}_boxes"]);
    }

    private static byte Bcd(int value) => (byte)(value / 10 * 16 + value % 10);

    /// <summary>How far a behaviour moves a sprite above and below where it is placed.</summary>
    public static (int Above, int Below) Reach(Behaviour behaviour) => behaviour switch
    {
        Behaviour.Fly => (8, 8),
        Behaviour.Jump => (21, 0),
        _ => (0, 0),
    };

    /// <summary>A frame with no body box can be hurt anywhere it is drawn.</summary>
    public static Box Body(SpriteFrame frame)
    {
        if (frame.Hurtbox is { } box) return box;
        var ink = (from y in Enumerable.Range(0, frame.Height) from x in Enumerable.Range(0, frame.Width)
                   where frame[x, y] == SpritePixel.Ink select (x, y)).ToList();
        if (ink.Count == 0) return default;
        var (left, top) = (ink.Min(p => p.x), ink.Min(p => p.y));
        return new Box(left, top, ink.Max(p => p.x) - left + 1, ink.Max(p => p.y) - top + 1);
    }

    /// <summary>Enemies hurt with their whole body unless an attack box says otherwise. Weapons need a box.</summary>
    public static Box Attack(Sprite sprite, SpriteFrame frame) =>
        frame.Hitbox ?? (sprite.Role is SpriteRole.Enemy or SpriteRole.Boss or SpriteRole.Shot ? Body(frame) : default);

    private static (byte Mask, byte Pixels)[][] Rows(Sprite sprite, SpriteFrame frame, bool left, int shift, int width)
    {
        var rows = new (byte Mask, byte Pixels)[sprite.Height][];
        for (var y = 0; y < sprite.Height; y++)
        {
            rows[y] = Enumerable.Repeat(((byte)0xFF, (byte)0), width).ToArray();
            for (var x = 0; x < sprite.Width; x++)
            {
                var source = left ? sprite.Width - 1 - x : x;
                var bit = (byte)(0x80 >> ((x + shift) & 7));
                ref var cell = ref rows[y][(x + shift) / 8];
                if (frame.IsSolid(source, y, sprite.Outline)) cell.Mask &= (byte)~bit;
                if (frame[source, y] == SpritePixel.Ink) cell.Pixels |= bit;
            }
        }
        return rows;
    }

    private static (int Top, int Height) Crop((byte Mask, byte Pixels)[][] rows, int step)
    {
        var used = Enumerable.Range(0, rows.Length).Where(y => rows[y].Any(b => b.Mask != 0xFF)).ToList();
        if (used.Count == 0) return (0, step);
        var top = used[0] / step * step;
        return (top, (used[^1] - top + step) / step * step);
    }
}
