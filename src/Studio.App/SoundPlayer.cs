using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Studio.App;

public interface ISoundPlayer
{
    void Play(byte[] wav);
    void Stop();
}

/// <summary>Plays a WAV with what the system already has: winmm on Windows, afplay on macOS, aplay on Linux.</summary>
/// <param name="file">Where to keep the sound while it plays.</param>
public sealed partial class SystemSoundPlayer(string? file = null) : ISoundPlayer
{
    private const uint Async = 0x0001, NoDefault = 0x0002, FileName = 0x0002_0000;
    private readonly string _file = file ?? Path.Combine(Path.GetTempPath(), $"spectrum-studio-{Environment.ProcessId}.wav");
    private Process? _process;

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(string? sound, IntPtr module, uint flags);

    public void Play(byte[] wav)
    {
        Stop();
        File.WriteAllBytes(_file, wav);
        if (OperatingSystem.IsWindows())
        {
            if (!PlaySound(_file, IntPtr.Zero, Async | NoDefault | FileName)) throw new IOException("Windows could not start it. Is there a sound device?");
        }
        else _process = Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "/usr/bin/afplay" : "aplay", [_file]) { UseShellExecute = false });
    }

    /// <summary>Never throws: at worst a small temporary file is left behind.</summary>
    public void Stop()
    {
        if (OperatingSystem.IsWindows()) PlaySound(null, IntPtr.Zero, 0);
        if (_process is { } process)
        {
            _process = null;
            try
            {
                process.Kill();
                process.WaitForExit(1000);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } // it has just ended by itself
            process.Dispose();
        }
        try { File.Delete(_file); } // does nothing if it is not there
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // still in use
    }
}
