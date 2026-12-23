using System.Diagnostics;
using System.Reflection;
using Studio.Core.Model;

namespace Studio.Core.Build;

public sealed record BuildResult(bool Success, IReadOnlyList<string> Messages, CompiledLevel Level, string OutputFolder)
{
    public string TapPath => Path.Combine(OutputFolder, "game.tap");
    public string TzxPath => Path.Combine(OutputFolder, "game.tzx");
    public string SnaPath => Path.Combine(OutputFolder, "game.sna");
}

/// <summary>Compiles a project to .tap, .tzx and .sna by generating data files and running sjasmplus.</summary>
public static class GameBuilder
{
    public static BuildResult Build(GameProject project, string outputFolder, string? assembler = null)
    {
        var folder = Path.GetFullPath(outputFolder);
        var level = LevelCompiler.Compile(project);
        var messages = new List<string>();
        BuildResult Fail(string message) => new(false, [.. messages, message], level, folder);

        messages.Add($"Tile pairs: {level.PairCount} of {EngineFormat.MaxPairs}");
        foreach (var clash in level.Clashes.Take(20))
            messages.Add($"Colour clash at column {clash.Column}, row {clash.Row}: {clash.Reason}");
        if (level.Clashes.Count > 20) messages.Add($"...and {level.Clashes.Count - 20} more colour clashes");
        if (!level.FitsPairBudget)
            return Fail($"Too many tile pairs: {level.PairCount}. Reuse more tile combinations to get to {EngineFormat.MaxPairs}.");

        foreach (var problem in LevelChecker.Check(project))
        {
            if (problem.StopsBuild) return Fail(problem.Message);
            messages.Add($"Check: {problem.Message}");
        }
        var sprites = SpriteCompiler.Compile(project);
        messages.AddRange(sprites.Messages);
        messages.Add($"Sprites: {sprites.Bytes:N0} of {EngineFormat.SpriteSpace:N0} bytes");
        if (sprites.Bytes > EngineFormat.SpriteSpace)
            return Fail("The sprites do not fit in memory. Remove some frames or enemy sprites.");

        var sound = SoundCompiler.Compile(project);
        messages.AddRange(sound.Messages);
        if (sound.Problem is { } silent) return Fail(silent);

        var tool = Toolchain.FindAssembler(assembler);
        if (tool is null)
            return Fail($"sjasmplus was not found. Install it, or set {Toolchain.AssemblerVariable} to its path.");

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "format.inc"), EngineFormat.ToAssembly(project.Map.Columns, project.Name));
        File.WriteAllBytes(Path.Combine(folder, "pairs.bin"), level.Pairs);
        File.WriteAllBytes(Path.Combine(folder, "attrs.bin"), level.Attributes);
        File.WriteAllBytes(Path.Combine(folder, "flags.bin"), level.Flags);
        File.WriteAllBytes(Path.Combine(folder, "map.bin"), level.Map);
        File.WriteAllText(Path.Combine(folder, "level.inc"), level.ChangesToAssembly());
        File.WriteAllText(Path.Combine(folder, "sprites.inc"), sprites.Assembly);
        File.WriteAllText(Path.Combine(folder, "sound.inc"), sound.Assembly);
        File.WriteAllBytes(Path.Combine(folder, "title.bin"), sound.Title);
        File.WriteAllBytes(Path.Combine(folder, "level.bin"), sound.Level);
        foreach (var name in new[] { "main.asm", "sprites.asm", "player.asm", "combat.asm", "game.asm", "sound.asm", "output.asm" })
            File.WriteAllText(Path.Combine(folder, name), ReadEngineSource(name));

        var (exitCode, output) = Toolchain.Run(tool, folder, "--nologo", "--msg=war", "--sym=game.sym", "main.asm");
        if (output.Length > 0) messages.Add(output);
        if (exitCode != 0) return Fail($"sjasmplus failed with exit code {exitCode}.");

        var result = new BuildResult(true, messages, level, folder);
        File.WriteAllBytes(result.TzxPath, TzxFile.FromTap(File.ReadAllBytes(result.TapPath)));
        messages.Add($"Built {result.TapPath} ({new FileInfo(result.TapPath).Length:N0} bytes)");
        return result;
    }

    private static string ReadEngineSource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"engine.{name}")
            ?? throw new InvalidOperationException($"The engine file {name} is missing from Studio.Core.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

public static class Toolchain
{
    public const string AssemblerVariable = "SPECTRUM_STUDIO_SJASMPLUS";

    /// <summary>An explicit path, then the environment variable, then a local .toolchain folder, then PATH.</summary>
    public static string? FindAssembler(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath)) return File.Exists(explicitPath) ? explicitPath : null;
        var configured = Environment.GetEnvironmentVariable(AssemblerVariable);
        if (!string.IsNullOrWhiteSpace(configured)) return File.Exists(configured) ? configured : null;

        var name = OperatingSystem.IsWindows() ? "sjasmplus.exe" : "sjasmplus";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            foreach (var candidate in new[]
                     {
                         Path.Combine(dir.FullName, name),
                         Path.Combine(dir.FullName, ".toolchain", "sjasmplus-src", name),
                     })
                if (File.Exists(candidate)) return candidate;

        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, name)).FirstOrDefault(File.Exists);
    }

    public static (int ExitCode, string Output) Run(string tool, string workingFolder, params string[] arguments)
    {
        var info = new ProcessStartInfo(tool, arguments)
        {
            WorkingDirectory = workingFolder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {tool}.");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, (output + error.Result).Trim());
    }
}

public static class TzxFile
{
    /// <summary>Wraps each TAP block in a TZX "standard speed data" block (ID 0x10).</summary>
    public static byte[] FromTap(byte[] tap)
    {
        using var stream = new MemoryStream();
        stream.Write("ZXTape!"u8);
        stream.Write([0x1A, 1, 20]);
        for (var at = 0; at < tap.Length;)
        {
            if (at + 2 > tap.Length) throw new InvalidDataException("The TAP file is truncated.");
            var size = 2 + tap[at] + 256 * tap[at + 1];
            if (at + size > tap.Length) throw new InvalidDataException("The TAP file is truncated.");
            stream.Write([0x10, 0xE8, 0x03]); // 1000 ms pause
            stream.Write(tap, at, size);
            at += size;
        }
        return stream.ToArray();
    }
}
