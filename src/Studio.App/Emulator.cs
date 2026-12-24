using System.Diagnostics;
using System.Text.Json;

namespace Studio.App;

/// <summary>Remembers the user's emulator and opens a built tape in it.</summary>
public static class Emulator
{
    private sealed record Settings(string? EmulatorPath);

    private static string? _chosen;

    public static string SettingsFile { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpectrumStudio", "settings.json");

    /// <summary>Setting it can fail to save, but it still counts until the studio closes.</summary>
    public static string? Path
    {
        get
        {
            if (_chosen is not null) return _chosen;
            try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile))?.EmulatorPath; }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
        }
        set
        {
            _chosen = value;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new Settings(value)));
        }
    }

    public static bool IsConfigured => Path is { } path && (File.Exists(path) || IsMacApp(path));

    /// <summary>A macOS application is a folder.</summary>
    private static bool IsMacApp(string path) => OperatingSystem.IsMacOS() && Directory.Exists(path);

    /// <summary>The macOS application that a chosen folder is, or is inside: double-clicking one in the folder picker opens it.</summary>
    public static string? MacAppAt(string folder)
    {
        for (var path = System.IO.Path.TrimEndingDirectorySeparator(folder); !string.IsNullOrEmpty(path); path = System.IO.Path.GetDirectoryName(path))
            if (System.IO.Path.GetExtension(path).Equals(".app", StringComparison.OrdinalIgnoreCase)) return path;
        return null;
    }

    public static void Launch(string tape)
    {
        var emulator = Path ?? throw new InvalidOperationException("No emulator has been chosen.");
        var info = IsMacApp(emulator)
            ? new ProcessStartInfo("open", ["-a", emulator, tape])
            : new ProcessStartInfo(emulator, [tape]);
        info.UseShellExecute = false;
        using var process = Process.Start(info);
    }
}
