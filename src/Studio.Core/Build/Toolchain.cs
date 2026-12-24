using System.Diagnostics;

namespace Studio.Core.Build;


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
