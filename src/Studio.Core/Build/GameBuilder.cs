using System.Reflection;
using System.Text;
using Studio.Core.Model;

namespace Studio.Core.Build;

public sealed record BuildResult(bool Success, IReadOnlyList<string> Messages, string OutputFolder)
{
    public string TapPath => Path.Combine(OutputFolder, "game.tap");
    public string TzxPath => Path.Combine(OutputFolder, "game.tzx");
    public string WavPath => Path.Combine(OutputFolder, "game.wav");
    /// <summary>The game with its first level, for a 48K. The rest have to come from tape.</summary>
    public string SnaPath => Path.Combine(OutputFolder, "game.sna");
    /// <summary>The whole game, for a 128K.</summary>
    public string Sna128Path => Path.Combine(OutputFolder, "game128.sna");
}

/// <summary>
/// Compiles a project to .tap, .tzx and .sna. Each level becomes two packed blocks: its tiles, and its map
/// with everything after it. Both are placed so that they unpack over themselves. A 48K loads them from tape
/// when it needs them, and a 128K keeps them all in its other memory banks. A title picture is a block before them.
/// </summary>
public static class GameBuilder
{
    private static readonly string[] EngineFiles =
        ["main.asm", "sprites.asm", "player.asm", "combat.asm", "boss.asm", "scores.asm", "controls.asm", "game.asm", "screens.asm", "levels.asm", "picture.asm", "sound.asm", "output.asm", "zx0.asm", "boot.asm"];

    private sealed record Block(string File, PackedData Packed, int Place, int Flag);

    private sealed record LevelParts(byte[] Tiles, byte[] Rest, Block[] Blocks, DataBlock Data, CompiledLevel Compiled);

    /// <param name="firstLevel">Counts from 0. A level under test can start the game instead of the first.</param>
    public static BuildResult Build(GameProject project, string outputFolder, string? assembler = null, int firstLevel = 0)
    {
        var folder = Path.GetFullPath(outputFolder);
        var messages = new List<string>();
        BuildResult Fail(string message) => new(false, [.. messages, message], folder);
        if (firstLevel < 0 || firstLevel >= project.Levels.Count) return Fail($"There is no level {firstLevel + 1}.");

        var sound = SoundCompiler.Compile(project);
        var shared = SpriteCompiler.CompileShared(project);
        messages.AddRange(shared.Messages);
        var levels = new List<LevelParts>();
        foreach (var level in project.Levels)
        {
            var name = project.Levels.Count == 1 ? "" : $"Level {levels.Count + 1}: ";
            var compiled = LevelCompiler.Compile(project, level);
            messages.Add($"{name}Tile pairs: {compiled.PairCount} of {EngineFormat.MaxPairs}");
            foreach (var clash in compiled.Clashes.Take(20))
                messages.Add($"{name}Colour clash at column {clash.Column}, row {clash.Row}: {clash.Reason}");
            if (compiled.Clashes.Count > 20) messages.Add($"{name}...and {compiled.Clashes.Count - 20} more colour clashes");
            if (!compiled.FitsPairBudget)
                return Fail($"{name}Too many tile pairs: {compiled.PairCount}. Reuse more tile combinations to get to {EngineFormat.MaxPairs}.");
            foreach (var problem in LevelChecker.Check(project, level))
            {
                if (problem.StopsBuild) return Fail(name + problem.Message);
                messages.Add($"{name}Check: {problem.Message}");
            }

            var sprites = SpriteCompiler.CompileLevel(project, level, compiled, SoundCompiler.Number(sound.Tunes, level.Tune));
            messages.AddRange(sprites.Messages.Where(m => !messages.Contains(m)));
            messages.Add($"{name}Sprites: {shared.Size + sprites.Size:N0} of {EngineFormat.SpriteSpace:N0} bytes");
            const string tooBig = "The sprites do not fit in memory. Remove some frames or enemy sprites.";
            if (shared.Size + sprites.Size > EngineFormat.SpriteSpace) return Fail(name + tooBig);

            var (rest, packed) = Pack(compiled, sprites);
            // Each block ends a little after its unpacked form does, so it is never overwritten before it is read.
            var places = new[] { EngineFormat.MapAddress + rest.Length, EngineFormat.InterruptTable }
                .Zip(packed, (end, p) => end + p.Delta - p.Bytes.Length).ToArray();
            if (EngineFormat.MapAddress + rest.Length + packed[0].Delta > 0x10000 - shared.Size) return Fail(name + tooBig);
            if (places[0] < EngineFormat.MapAddress || places[1] < EngineFormat.PairsAddress || packed[1].Delta > MostTileDelta)
                return Fail($"{name}The level's tiles, map or sprites cannot be packed. Repeat more of them.");
            var flag = EngineFormat.LevelFlag + levels.Count * 2;
            levels.Add(new(compiled.Tiles, rest,
                [new($"level{levels.Count + 1}b.zx0", packed[0], places[0], flag), new($"level{levels.Count + 1}a.zx0", packed[1], places[1], flag + 1)],
                sprites.Data, compiled));
            if (project.Levels.Count > 1) messages.Add($"{name}Packed: {packed.Sum(p => p.Bytes.Length):N0} bytes");
        }
        messages.AddRange(sound.Messages);
        if (sound.Problem is { } silent) return Fail(silent);

        var picture = project.TitlePicture is { } titlePicture ? PictureCompiler.Compile(titlePicture, sound) : null;
        if (picture is not null) messages.Add(picture.Message);
        var banks = new BankPacker();
        var tuneSizes = sound.Tunes.Select(SoundCompiler.PackedSize).ToList();
        var blocks = levels.SelectMany(l => l.Blocks).ToList();
        if (picture is not null) blocks.Insert(0, new("picture.zx0", picture.Packed, EngineFormat.PairsAddress, EngineFormat.PictureFlag));
        if (banks.Place(tuneSizes, BankPacker.MusicBanks) is not { } tunePlaces
            || banks.Place([.. blocks.Select(b => b.Packed.Bytes.Length)], BankPacker.LevelBanks) is not { } blockPlaces)
            return Fail($"The levels, music and title picture need {blocks.Sum(b => b.Packed.Bytes.Length) + tuneSizes.Sum():N0} bytes, and do not fit in the 128K's {BankPacker.Space:N0} spare bytes. Use fewer or simpler levels.");
        messages.Add($"128K memory for levels, music and title picture: {banks.Used:N0} of {BankPacker.Space:N0} bytes");
        var tunes = sound.Tunes.Select((t, i) => SoundCompiler.Pack(t, tunePlaces[i].Address)).ToList();

        var tool = Toolchain.FindAssembler(assembler);
        if (tool is null)
            return Fail($"sjasmplus was not found. Install it, or set {Toolchain.AssemblerVariable} to its path.");

        Directory.CreateDirectory(folder);
        void Text(string name, string content) => File.WriteAllText(Path.Combine(folder, name), content);
        void Bytes(string name, byte[] content) => File.WriteAllBytes(Path.Combine(folder, name), content);
        Text("format.inc", EngineFormat.ToAssembly(project.Name, firstLevel));
        Text("sprites.inc", shared.Assembly);
        Text("sound.inc", sound.Assembly);
        Text("levels.inc", LevelsToAssembly());
        Bytes("shared.bin", shared.Data.ToArray());
        for (var i = 0; i < levels.Count; i++)
        {
            Bytes($"level{i + 1}a.bin", levels[i].Tiles);
            Bytes($"level{i + 1}b.bin", levels[i].Rest);
            foreach (var block in levels[i].Blocks) Bytes(block.File, block.Packed.Bytes);
        }
        if (picture is not null)
        {
            Bytes("picture.scr", project.TitlePicture!.Screen.ToArray());
            Bytes("picture.zx0", picture.Packed.Bytes);
        }
        for (var i = 0; i < tunes.Count; i++) Bytes($"tune{i + 1}.bin", tunes[i]);
        foreach (var name in EngineFiles) Text(name, ReadEngineSource(name));

        bool Assemble(params string[] arguments)
        {
            var (exitCode, output) = Toolchain.Run(tool, folder, ["--nologo", "--msg=war", .. arguments]);
            if (output.Length > 0) messages.Add(output);
            if (exitCode != 0) messages.Add($"sjasmplus failed with exit code {exitCode}.");
            return exitCode == 0;
        }
        byte[] Read(string name) => File.ReadAllBytes(Path.Combine(folder, name));
        // The engine, once for each machine's snapshot, then the program that unpacks it from tape.
        if (!Assemble("--sym=game.sym", "main.asm") || !Assemble("-DMACHINE_128", "main.asm")) return new(false, messages, folder);
        foreach (var name in new[] { "low", "code" }) Bytes($"{name}.zx0", Zx0.Pack(Read($"{name}.bin")).Bytes);
        if (!Assemble("boot.asm")) return new(false, messages, folder);

        var tape = new List<TapeBlock>(TapeBlock.Loader("loader", EngineFormat.SoundAddress - 1, shared.Size > 0 ? 2 : 1, EngineFormat.BootAddress));
        if (shared.Size > 0)
        {
            var packed = Zx0.Pack(shared.Data.ToArray()).Bytes;
            if (packed.Length > EngineFormat.TilesSize) return Fail("The player and weapon sprites do not fit on the tape. Remove some frames.");
            tape.AddRange(TapeBlock.Code("sprites", packed, EngineFormat.PairsAddress));
        }
        tape.AddRange(TapeBlock.Code("game", Read("boot.bin"), EngineFormat.BootAddress));
        if (picture is not null) tape.Add(new TapeBlock(EngineFormat.PictureFlag, picture.Packed.Bytes));
        foreach (var level in levels)
            tape.AddRange(level.Blocks.Select((b, i) => new TapeBlock((byte)b.Flag, b.Packed.Bytes, ThenStop: i == level.Blocks.Length - 1)));
        tape.AddRange(tunes.Select((t, i) => new TapeBlock((byte)(EngineFormat.TuneFlag + i + 1), t)));

        var result = new BuildResult(true, messages, folder);
        File.WriteAllBytes(result.TapPath, TapeFile.ToTap(tape));
        File.WriteAllBytes(result.TzxPath, TapeFile.ToTzx(tape, EngineFormat.Printable(project.Name, EngineFormat.MaxTitleLength)));
        File.WriteAllBytes(result.WavPath, TapeFile.ToWav(tape));
        if (firstLevel > 0) messages.Add($"This build starts at level {firstLevel + 1}, for testing");
        messages.Add($"Built {result.TapPath} ({new FileInfo(result.TapPath).Length:N0} bytes)");
        return result;

        string LevelsToAssembly()
        {
            var text = new StringBuilder("; Generated by Studio.Core - do not edit\n");
            void Equ(string name, int value) => text.Append($"{name} EQU {value}\n");
            var most = project.Levels.Max(l => SpriteCompiler.Spawns(project, l));
            Equ("LEVEL_COUNT", levels.Count);
            Equ("TUNE_COUNT", tunes.Count);
            Equ("SPAWN_COUNT", most);
            Equ("HAS_BOSS", most > 0 && project.Levels.Any(l => SpriteCompiler.BossOf(project, l) is not null) ? 1 : 0);
            Equ("ENEMY_COUNT", Math.Min(most, EngineFormat.ActiveEnemies));
            Equ("CRUMBLE_CELLS", levels.Max(l => l.Compiled.CrumbleCells));
            Equ("PICKUP_CELLS", levels.Max(l => l.Compiled.PickupCells));
            for (var i = 0; i < levels.Count; i++)
            {
                Equ($"L{i + 1}_end", levels[i].Data.Here);
                foreach (var (label, at) in levels[i].Data.Labels) Equ($"L{i + 1}_{label}", at);
            }
            Equ("HAS_PICTURE", picture is null ? 0 : 1);
            Equ("PICTURE_KEPT", picture is { FitsIn48K: true } ? 1 : 0);
            Equ("PICTURE_MESSAGE", project.TitlePictureMessage ? 1 : 0);
            Equ("PICTURE_START", project.TitlePicture is { } p ? p.Screen[0] | p.Screen[1] << 8 : 0);
            // flag on tape, bank, address there, length, and for levels where to put it before unpacking
            void Entry(Block b, BankPlace place) =>
                text.Append($"        DB {b.Flag}, {place.Bank + EngineFormat.BankWithRom}\n        DW {place.Address}, {b.Packed.Bytes.Length}, {b.Place}\n");
            var others = picture is null ? 0 : 1; // blocks before the levels'
            text.Append("    MACRO PICTURE_TABLE\n");
            for (var i = 0; i < others; i++) Entry(blocks[i], blockPlaces[i]);
            text.Append("    ENDM\n    MACRO LEVEL_TABLE\n");
            for (var i = others; i < blocks.Count; i++) Entry(blocks[i], blockPlaces[i]);
            text.Append("    ENDM\n    MACRO TUNE_TABLE\n");
            for (var i = 0; i < tunes.Count; i++)
                text.Append($"        DB {EngineFormat.TuneFlag + i + 1}, {tunePlaces[i].Bank + EngineFormat.BankWithRom}\n        DW {tunePlaces[i].Address}, {tunes[i].Length}\n");
            text.Append("    ENDM\n    MACRO BANK_DATA\n");
            foreach (var (file, place) in blocks.Select(b => b.File).Zip(blockPlaces).Concat(tunePlaces.Select((p, i) => ($"tune{i + 1}.bin", p))))
                text.Append($"        SLOT 3\n        PAGE {place.Bank}\n        ORG {place.Address}\n        INCBIN \"{file}\"\n");
            text.Append($"    ENDM\n    MACRO FIRST_LEVEL_DATA\n        ORG PAIRS\n        INCBIN \"level{firstLevel + 1}a.bin\"\n");
            text.Append($"        ORG MAP\n        INCBIN \"level{firstLevel + 1}b.bin\"\n");
            return text.Append("    ENDM\n").ToString();
        }
    }

    /// <summary>A level's two blocks: its map with everything after it, then its tiles.</summary>
    internal static (byte[] AfterTiles, PackedData[] Packed) Pack(CompiledLevel compiled, LevelSprites sprites)
    {
        byte[] rest = [.. compiled.Map, .. sprites.Data.ToArray()];
        return (rest, new[] { rest, compiled.Tiles }.AsParallel().AsOrdered().Select(Zx0.Pack).ToArray());
    }

    /// <summary>The packed tiles may run this far into the interrupt table, which is written again afterwards.</summary>
    private const int MostTileDelta = 250;

    private static string ReadEngineSource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"engine.{name}")
            ?? throw new InvalidOperationException($"The engine file {name} is missing from Studio.Core.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
