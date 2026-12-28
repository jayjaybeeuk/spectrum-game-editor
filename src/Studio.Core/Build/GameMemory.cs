using Studio.Core.Model;

namespace Studio.Core.Build;

/// <summary>How much of something limited is used.</summary>
/// <param name="Fits">Usually the same as being within the space, but parts that cannot be split may not fit in what is left.</param>
public sealed record MemoryUse(int Used, int Space, bool Fits)
{
    /// <summary>From here on there is little room for more.</summary>
    private const double NearlyFull = 0.9;

    public MemoryUse(int used, int space) : this(used, space, used <= space) { }

    public double Share => (double)Used / Space;
    /// <summary>Never says 100% before it is full.</summary>
    public int Percent => Used < Space ? Math.Min(99, (int)Math.Round(Share * 100)) : (int)Math.Ceiling(Share * 100);
    public bool IsNearlyFull => Fits && Share >= NearlyFull;
}

/// <param name="Sprites">The level's settings, enemies and vanishing tiles, with the player and weapon that every level has.</param>
/// <param name="Packed">What the level takes on tape, and of a 128K's other banks. Null if it has too many pairs to pack.</param>
public sealed record LevelMemory(string Name, MemoryUse Pairs, MemoryUse Sprites, int? Packed);

/// <summary>What a game takes of each kind of Spectrum memory that it can run out of.</summary>
/// <param name="Sound">Effects and the 48K's title tune.</param>
/// <param name="Music">The two banks that a 128K can play music from.</param>
/// <param name="Banks">All five of a 128K's other banks: levels, music and title picture.</param>
/// <param name="Picture">The packed title picture's part of that.</param>
public sealed record GameMemory(IReadOnlyList<LevelMemory> Levels, MemoryUse Sound, MemoryUse Music, MemoryUse Banks, int Picture)
{
    /// <summary>Packing can take a while, so call this in the background, with a project that nothing else changes.</summary>
    public static GameMemory Measure(GameProject project)
    {
        var sound = SoundCompiler.Compile(project);
        var shared = SpriteCompiler.CompileShared(project).Size;
        var blocks = new List<int>();
        var levels = new List<LevelMemory>();
        foreach (var level in project.Levels)
        {
            var compiled = LevelCompiler.Compile(project, level);
            var sprites = SpriteCompiler.CompileLevel(project, level, compiled, SoundCompiler.Number(sound.Tunes, level.Tune));
            int? packed = null;
            if (compiled.FitsPairBudget)
            {
                var sizes = GameBuilder.Pack(compiled, sprites).Packed.Select(p => p.Bytes.Length).ToList();
                blocks.AddRange(sizes);
                packed = sizes.Sum();
            }
            var name = string.IsNullOrWhiteSpace(level.Name) ? project.Name : level.Name;
            levels.Add(new($"{levels.Count + 1}. {name}", new(compiled.PairCount, EngineFormat.MaxPairs), new(shared + sprites.Size, EngineFormat.SpriteSpace), packed));
        }
        var picture = project.TitlePicture is { } title ? PictureCompiler.Compile(title, sound).Packed.Bytes.Length : 0;
        if (picture > 0) blocks.Insert(0, picture);

        var tunes = sound.Tunes.Select(SoundCompiler.PackedSize).ToList();
        var banks = new BankPacker();
        var musicFits = banks.Place(tunes, BankPacker.MusicBanks) is not null;
        var allFits = musicFits && banks.Place(blocks, BankPacker.LevelBanks) is not null;
        return new(levels, new(sound.Size, EngineFormat.SoundSpace),
            new(tunes.Sum(), BankPacker.MusicBanks.Length * EngineFormat.BankSize, musicFits),
            new(tunes.Sum() + blocks.Sum(), BankPacker.Space, allFits), picture);
    }
}
