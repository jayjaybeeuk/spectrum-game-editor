using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Studio.App;

public interface ISoundPlayer
{
    void Play(byte[] wav);
    void Stop();
}

/// <summary>Plays a WAV with what the system already has: winmm on Windows, afplay on macOS, aplay on Linux.</summary>
public sealed partial class SystemSoundPlayer : ISoundPlayer
{
    private const uint Async = 0x0001, NoDefault = 0x0002, FileName = 0x0002_0000;
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"spectrum-studio-{Environment.ProcessId}.wav");
    private Process? _process;

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(string? sound, IntPtr module, uint flags);

    public void Play(byte[] wav)
    {
        Stop();
        File.WriteAllBytes(_file, wav);
        if (OperatingSystem.IsWindows()) PlaySound(_file, IntPtr.Zero, Async | NoDefault | FileName);
        else _process = Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "/usr/bin/afplay" : "aplay", [_file]) { UseShellExecute = false });
    }

    public void Stop()
    {
        if (OperatingSystem.IsWindows()) PlaySound(null, IntPtr.Zero, 0);
        if (_process is { } process)
        {
            if (!process.HasExited) process.Kill();
            process.WaitForExit(1000);
            process.Dispose();
            _process = null;
        }
        File.Delete(_file); // does nothing if it is not there
    }
}
