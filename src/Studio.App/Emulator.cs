using System.Diagnostics;
using System.Text.Json;

namespace Studio.App;

/// <summary>Remembers the user's emulator and opens a built tape in it.</summary>
public static class Emulator
{
    private sealed record Settings(string? EmulatorPath);

    private static string SettingsFile => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpectrumStudio", "settings.json");

    public static string? Path
    {
        get
        {
            try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile))?.EmulatorPath; }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
        }
        set
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new Settings(value)));
        }
    }

    public static bool IsConfigured => Path is { } path && (File.Exists(path) || Directory.Exists(path));

    public static void Launch(string tape)
    {
        var emulator = Path ?? throw new InvalidOperationException("No emulator has been chosen.");
        // A macOS application is a folder, so it has to be started through "open".
        var info = Directory.Exists(emulator)
            ? new ProcessStartInfo("open", ["-a", emulator, tape])
            : new ProcessStartInfo(emulator, [tape]);
        info.UseShellExecute = false;
        using var process = Process.Start(info);
    }
}
