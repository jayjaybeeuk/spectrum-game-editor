using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio.Core.Model;

public sealed class GameProject
{
    public const int MaxTiles = 256;
    public const int MaxLevels = 16;
    private const int CurrentVersion = 8;

    public string Name { get; set; } = "Untitled";
    public List<Tile> Tiles { get; } = [];
    /// <summary>In the order they are played. There is always at least one.</summary>
    public List<GameLevel> Levels { get; } = [];
    public List<Sprite> Sprites { get; } = [];
    public List<Block> Blocks { get; } = [];
    public Tune? TitleTune { get; set; }
    /// <summary>Fills the title screen, in place of the game's name and the keys.</summary>
    public Picture? TitlePicture { get; set; }
    /// <summary>Print "PRESS SPACE TO START" along the bottom of the title picture.</summary>
    public bool TitlePictureMessage { get; set; } = true;
    /// <summary>The steps of each effect. One with no steps is silent.</summary>
    public Dictionary<SoundEvent, List<SoundStep>> Effects { get; } = Enum.GetValues<SoundEvent>().ToDictionary(e => e, _ => new List<SoundStep>());

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    // Pixels and map rows are stored as text so changes are readable in a git diff.
    private sealed record TileFile(string Name, int Ink, int Paper, bool Bright, string Flags, string[] Pixels, string? Pickup);
    private sealed record FrameFile(string[] Pixels, int[]? Hurtbox, int[]? Hitbox);
    private sealed record AnimationFile(string Name, string Steps);
    private sealed record SpriteFile(string Name, string Role, int Width, int Height, bool Outline, int OffsetX, int OffsetY,
        FrameFile[] Frames, AnimationFile[] Animations, FoeFile? Enemy);
    private sealed record FoeFile(string Behaviour, int Health, int Damage, int Points);
    private sealed record BlockFile(string Name, int[] Tiles);
    private sealed record EnemyFile(int Sprite, int Column, int Row, int Left, int Right);
    private sealed record TuneFile(string Name, int Loop, string Data); // register values, deflated
    // Version 1 had no sprites. Version 2 had no blocks, start or enemies.
    // Version 3 had no pickups or enemy behaviour. Version 4 had no sound. Version 5 had one level, kept in the project itself.
    // Version 6 had no bosses. Version 7 had no title picture.
    private sealed record PictureFile(string Data, bool StartMessage = true); // a .scr file, deflated
    private sealed record LevelFile(string Name, int[]? Start, EnemyFile[]? Enemies, int? Tune, string[]? Map); // Tune counts from 0
    private sealed record ProjectFile(int Version, string Name, TileFile[] Tiles, SpriteFile[]? Sprites,
        BlockFile[]? Blocks, Dictionary<string, string>? Effects, TuneFile? TitleTune, TuneFile[]? Tunes, LevelFile[]? Levels, PictureFile? TitlePicture = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Map = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? Start = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EnemyFile[]? Enemies = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TuneFile? LevelTune = null);

    private const string PixelLetters = ".#o"; // clear, ink, paper

    public void Save(string path) => File.WriteAllText(path, ToJson());

    public static GameProject Load(string path) => FromJson(File.ReadAllText(path));

    public string ToJson()
    {
        var tiles = Tiles.Select(t => new TileFile(
            t.Name, t.Attribute.Ink, t.Attribute.Paper, t.Attribute.Bright, t.Flags.ToString(),
            Enumerable.Range(0, Tile.Size)
                .Select(y => string.Concat(Enumerable.Range(0, Tile.Size).Select(x => t[x, y] ? '#' : '.')))
                .ToArray(), t.Pickup == Pickup.None ? null : t.Pickup.ToString()));
        // Levels may share a tune, so each is stored once.
        var tunes = Levels.Select(l => l.Tune).OfType<Tune>().Distinct(Tune.SameSound).ToList();
        var levels = Levels.Select(l => new LevelFile(l.Name, [l.Start.Column, l.Start.Row],
            l.Enemies.Select(e => new EnemyFile(e.Sprite, e.At.Column, e.At.Row, e.Left, e.Right)).ToArray(),
            l.Tune is { } t ? tunes.FindIndex(o => Tune.SameSound.Equals(o, t)) : null,
            Enumerable.Range(0, TileMap.Rows)
                .Select(r => string.Concat(Enumerable.Range(0, l.Map.Columns).Select(c => l.Map[c, r].ToString("X2")))).ToArray()));
        var sprites = Sprites.Select(s => new SpriteFile(
            s.Name, s.Role.ToString(), s.Width, s.Height, s.Outline, s.OffsetX, s.OffsetY,
            s.Frames.Select(f => new FrameFile(
                Enumerable.Range(0, f.Height)
                    .Select(y => string.Concat(Enumerable.Range(0, f.Width).Select(x => PixelLetters[(int)f[x, y]])))
                    .ToArray(), ToArray(f.Hurtbox), ToArray(f.Hitbox))).ToArray(),
            s.Animations.Select(a => new AnimationFile(
                a.Name, string.Join(' ', a.Steps.Select(step => $"{step.Frame}x{step.Duration}")))).ToArray(),
            s.Role is SpriteRole.Enemy or SpriteRole.Boss or SpriteRole.Shot ? new FoeFile(s.Behaviour.ToString(), s.Health, s.Damage, s.Points) : null));
        return JsonSerializer.Serialize(new ProjectFile(CurrentVersion, Name, tiles.ToArray(), sprites.ToArray(),
            Blocks.Select(b => new BlockFile(b.Name, b.Tiles.Select(t => (int)t).ToArray())).ToArray(),
            Effects.Where(e => e.Value.Count > 0).ToDictionary(e => e.Key.ToString(), e => string.Join(' ', e.Value)),
            ToFile(TitleTune), tunes.Select(t => ToFile(t)!).ToArray(), levels.ToArray(),
            TitlePicture is { } picture ? new PictureFile(picture.Stored ??= Deflate(picture.Screen), TitlePictureMessage) : null), Json);
    }

    public static GameProject FromJson(string json)
    {
        var file = JsonSerializer.Deserialize<ProjectFile>(json, Json)
            ?? throw new InvalidDataException("The project file is empty.");
        if (file.Version is not (>= 1 and <= CurrentVersion)) throw new InvalidDataException($"Project version {file.Version} is not supported.");
        if (file.Tiles is null || file.Tiles.Length is 0 or > MaxTiles)
            throw new InvalidDataException($"A project needs between 1 and {MaxTiles} tiles.");

        var project = new GameProject { Name = file.Name ?? "Untitled" };
        foreach (var t in All(file.Tiles, "tiles"))
        {
            if (t.Pixels is null || t.Pixels.Length != Tile.Size || t.Pixels.Any(p => p?.Length != Tile.Size))
                throw new InvalidDataException($"Tile '{t.Name}' is not 8x8.");
            var tile = new Tile
            {
                Name = t.Name ?? "",
                Attribute = new ZxAttribute(t.Ink, t.Paper, t.Bright),
                Flags = Need(t.Flags, $"The behaviour of tile '{t.Name}'").Split(',').Aggregate(TileFlags.None, (all, name) => all | ReadName<TileFlags>(name.Trim())),
                Pickup = ReadName<Pickup>(t.Pickup ?? nameof(Pickup.None)),
            };
            for (var y = 0; y < Tile.Size; y++)
                for (var x = 0; x < Tile.Size; x++)
                    tile[x, y] = t.Pixels[y][x] == '#';
            project.Tiles.Add(tile);
        }
        foreach (var sprite in All(file.Sprites, "sprites")) project.Sprites.Add(ReadSprite(sprite));
        ReadBlocks(project, file.Blocks);
        var tunes = (file.Version < 6 ? file.LevelTune is null ? [] : [file.LevelTune] : All(file.Tunes, "tunes")).Select(t => FromFile(t)!).ToList();
        var levels = file.Version < 6 ? [new LevelFile("", file.Start, file.Enemies, tunes.Count > 0 ? 0 : null, file.Map)] : All(file.Levels, "levels");
        if (levels.Length is 0 or > MaxLevels) throw new InvalidDataException($"A project needs between 1 and {MaxLevels} levels.");
        foreach (var level in levels) project.Levels.Add(ReadLevel(project, level, tunes));
        foreach (var (name, steps) in file.Effects ?? [])
            project.Effects[ReadName<SoundEvent>(name)].AddRange(Need(steps, $"The sound effect {name}").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(SoundStep.Parse));
        if (project.Effects.Values.Any(e => e.Count > SoundStep.MaxSteps))
            throw new InvalidDataException($"A sound effect can have at most {SoundStep.MaxSteps} steps.");
        project.TitleTune = FromFile(file.TitleTune);
        if (file.TitlePicture is { } picture)
        {
            const string what = "The title picture";
            project.TitlePicture = new Picture(Inflate(Need(picture.Data, what), Picture.Size, what)) { Stored = picture.Data };
            project.TitlePictureMessage = picture.StartMessage;
        }
        return project;
    }

    private static TuneFile? ToFile(Tune? tune) =>
        tune is null ? null : new TuneFile(tune.Name, tune.LoopFrame, tune.Stored ??= Deflate(tune.Registers));

    private static Tune? FromFile(TuneFile? file)
    {
        if (file is null) return null;
        var what = $"The tune '{file.Name}'";
        return new Tune(file.Name ?? "", Inflate(Need(file.Data, what), Tune.MaxFrames * Tune.RegisterCount, what), file.Loop) { Stored = file.Data };
    }

    private static string Deflate(ReadOnlySpan<byte> data)
    {
        using var packed = new MemoryStream();
        using (var deflate = new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionLevel.SmallestSize))
            deflate.Write(data);
        return Convert.ToBase64String(packed.ToArray());
    }

    /// <summary>Reads one byte more than there should be at most, whatever the file claims, so that too many can be noticed.</summary>
    private static byte[] Inflate(string text, int most, string what)
    {
        try
        {
            using var deflate = new System.IO.Compression.DeflateStream(new MemoryStream(Convert.FromBase64String(text)),
                System.IO.Compression.CompressionMode.Decompress);
            var data = new byte[most + 1];
            return data[..deflate.ReadAtLeast(data, data.Length, throwOnEndOfStream: false)];
        }
        catch (FormatException) { throw new InvalidDataException($"{what} is damaged."); }
    }

    private static void ReadBlocks(GameProject project, BlockFile[]? blocks)
    {
        foreach (var b in All(blocks, "blocks"))
        {
            if (b.Tiles is not { Length: Block.Size * Block.Size } || b.Tiles.Any(t => t < 0 || t >= project.Tiles.Count))
                throw new InvalidDataException($"Block '{b.Name}' needs four tiles that exist.");
            var block = new Block { Name = b.Name ?? "" };
            for (var i = 0; i < b.Tiles.Length; i++) block.Tiles[i] = (byte)b.Tiles[i];
            project.Blocks.Add(block);
        }
    }

    private static GameLevel ReadLevel(GameProject project, LevelFile file, List<Tune> tunes)
    {
        if (file.Map is null || file.Map.Length != TileMap.Rows || file.Map.Any(r => r is null || r.Length != file.Map[0].Length || r.Length % 2 != 0))
            throw new InvalidDataException($"The map must have {TileMap.Rows} rows of equal length.");
        var level = new GameLevel { Name = file.Name ?? "", Map = new TileMap(file.Map[0].Length / 2) };
        for (var r = 0; r < TileMap.Rows; r++)
            for (var c = 0; c < level.Map.Columns; c++)
            {
                if (!byte.TryParse(file.Map[r].AsSpan(c * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id))
                    throw new InvalidDataException($"The map has '{file.Map[r].Substring(c * 2, 2)}' at column {c}, row {r}, which is not a tile number.");
                if (id >= project.Tiles.Count) throw new InvalidDataException($"The map uses tile {id}, which does not exist.");
                level.Map[c, r] = id;
            }
        Cell InMap(int column, int row, string what) =>
            column >= 0 && column < level.Map.Columns && row is >= 0 and < TileMap.Rows
                ? new Cell(column, row) : throw new InvalidDataException($"{what} is outside the map.");

        if (file.Start is not null)
            level.Start = file.Start is [var column, var row]
                ? InMap(column, row, "The player start") : throw new InvalidDataException("The player start needs a column and a row.");
        foreach (var e in All(file.Enemies, "enemies"))
        {
            if (e.Sprite < 0 || e.Sprite >= project.Sprites.Count || !project.Sprites[e.Sprite].IsFoe)
                throw new InvalidDataException($"An enemy uses sprite {e.Sprite}, which is not an enemy sprite.");
            if (e.Left < 0 || e.Right < 0) throw new InvalidDataException("An enemy patrol cannot be negative.");
            level.Enemies.Add(new EnemySpawn(e.Sprite, InMap(e.Column, e.Row, "An enemy"), e.Left, e.Right));
        }
        if (file.Tune is { } tune)
            level.Tune = tune >= 0 && tune < tunes.Count ? tunes[tune] : throw new InvalidDataException($"A level uses tune {tune}, which does not exist.");
        return level;
    }

    /// <summary>Only a name will do: Enum.Parse also takes numbers, even ones that mean nothing.</summary>
    private static T ReadName<T>(string? name) where T : struct, Enum =>
        Enum.GetNames<T>().Contains(name) ? Enum.Parse<T>(name!) : throw new InvalidDataException($"'{name}' is not a known {typeof(T).Name}.");

    private static T Need<T>(T? value, string what) where T : class => value ?? throw new InvalidDataException($"{what} is missing.");

    /// <summary>A list that was left out is empty, but one with a gap in it is a mistake.</summary>
    private static T[] All<T>(T?[]? list, string what) where T : class =>
        list is null ? [] : list.Contains(null) ? throw new InvalidDataException($"The list of {what} has an empty entry.") : [.. list.OfType<T>()];

    private static Sprite ReadSprite(SpriteFile file)
    {
        var sprite = new Sprite(file.Width, file.Height)
        {
            Name = file.Name ?? "", Role = ReadName<SpriteRole>(file.Role), Outline = file.Outline,
            OffsetX = file.OffsetX, OffsetY = file.OffsetY,
        };
        if ((sprite.Role == SpriteRole.Boss) != (sprite.Height == Sprite.BossHeight) || (sprite.Role == SpriteRole.Shot) != ((sprite.Width, sprite.Height) == (16, 8)))
            throw new InvalidDataException($"The {sprite.Role} sprite '{file.Name}' cannot be {file.Width}x{file.Height}.");
        if (sprite.Role == SpriteRole.Player && (sprite.Width, sprite.Height) != (24, 24))
            throw new InvalidDataException($"The player '{file.Name}' has to be 24x24, not {file.Width}x{file.Height}.");
        if (file.Enemy is { } foe)
        {
            if (foe.Health < 1 || foe.Health > sprite.MostHealth || foe.Damage is < 0 or > Sprite.MaxDamage
                || foe.Points is < 0 or > Sprite.MaxPoints || foe.Points % 10 != 0)
                throw new InvalidDataException($"Sprite '{file.Name}' has health, damage or points out of range.");
            (sprite.Behaviour, sprite.Health, sprite.Damage, sprite.Points) =
                (ReadName<Behaviour>(foe.Behaviour), foe.Health, foe.Damage, foe.Points);
        }
        if (file.Frames is null || file.Frames.Length is 0 or > Sprite.MaxFrames)
            throw new InvalidDataException($"Sprite '{file.Name}' needs between 1 and {Sprite.MaxFrames} frames.");
        foreach (var f in All(file.Frames, "frames"))
        {
            if (f.Pixels is null || f.Pixels.Length != file.Height || f.Pixels.Any(p => p?.Length != file.Width))
                throw new InvalidDataException($"Sprite '{file.Name}' has a frame that is not {file.Width}x{file.Height}.");
            var frame = new SpriteFrame(file.Width, file.Height) { Hurtbox = ToBox(f.Hurtbox, file), Hitbox = ToBox(f.Hitbox, file) };
            for (var y = 0; y < file.Height; y++)
                for (var x = 0; x < file.Width; x++)
                    frame[x, y] = (SpritePixel)Math.Max(0, PixelLetters.IndexOf(f.Pixels[y][x]));
            sprite.Frames.Add(frame);
        }
        foreach (var a in All(file.Animations, "animations"))
        {
            var animation = new SpriteAnimation { Name = a.Name ?? "" };
            foreach (var step in Need(a.Steps, $"The list of steps for '{file.Name}' {a.Name}").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = step.Split('x');
                if (parts.Length != 2 || !int.TryParse(parts[0], out var frame) || !int.TryParse(parts[1], out var duration)
                    || frame < 0 || frame >= sprite.Frames.Count || duration is < 1 or > SpriteAnimation.MaxDuration)
                    throw new InvalidDataException($"Sprite '{file.Name}' has a bad animation step '{step}'.");
                animation.Steps.Add(new AnimationStep(frame, duration));
            }
            sprite.Animations.Add(animation);
        }
        return sprite;
    }

    private static int[]? ToArray(Box? box) => box is { } b ? [b.X, b.Y, b.Width, b.Height] : null;

    private static Box? ToBox(int[]? values, SpriteFile sprite) => values switch
    {
        null => null,
        [>= 0 and var x, >= 0 and var y, > 0 and var width, > 0 and var height] when x <= sprite.Width - width && y <= sprite.Height - height
            => new Box(x, y, width, height),
        [_, _, _, _] => throw new InvalidDataException($"Sprite '{sprite.Name}' has a box that is empty or reaches outside its {sprite.Width}x{sprite.Height} frame."),
        _ => throw new InvalidDataException("A box needs four numbers: x, y, width and height."),
    };
}

public sealed class TileMap
{
    public const int Rows = EngineFormat.WindowRows;
    private readonly byte[] _cells;

    public TileMap(int columns)
    {
        if (columns is < EngineFormat.WindowColumns or > EngineFormat.MaxMapColumns)
            throw new InvalidDataException(
                $"A map must be {EngineFormat.WindowColumns} to {EngineFormat.MaxMapColumns} columns wide.");
        Columns = columns;
        _cells = new byte[columns * Rows];
    }

    public int Columns { get; }

    public byte this[int column, int row]
    {
        get => _cells[row * Columns + column];
        set => _cells[row * Columns + column] = value;
    }
}
