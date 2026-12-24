using Studio.App;
using Studio.Core.Build;

namespace Studio.Tests;

/// <summary>What leaves the studio: the sound of the tape, and the packaged app's own build option.</summary>
public class ReleaseTests
{
    /// <summary>Listens as the ROM does: the time between edges says what each pulse is.</summary>
    private static List<byte[]> Listen(byte[] wav)
    {
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length - 44, BitConverter.ToInt32(wav, 40));
        var rate = BitConverter.ToInt32(wav, 24);
        List<int> pulses = [];
        for (int i = 45, last = 44; i < wav.Length; i++)
            if (wav[i] != wav[i - 1])
            {
                pulses.Add((int)((i - last) * 3_500_000L / rate));
                last = i;
            }
        var blocks = new List<byte[]>();
        for (var at = 0; at < pulses.Count; at++)
        {
            var pilot = 0;
            while (at < pulses.Count && pulses[at] is > 2000 and < 2350) (pilot, at) = (pilot + 1, at + 1);
            if (pilot < 256) continue;
            at += 2; // the two short pulses that start the data
            var (bytes, value, bits) = (new List<byte>(), 0, 0);
            for (; at + 1 < pulses.Count && pulses[at] + pulses[at + 1] < 4000; at += 2)
            {
                value = value * 2 + (pulses[at] + pulses[at + 1] > 2565 ? 1 : 0);
                if (++bits % 8 == 0) bytes.Add((byte)value);
            }
            Assert.Equal(0, bits % 8);
            blocks.Add([.. bytes]);
        }
        return blocks;
    }

    [Fact]
    public void The_sound_of_a_tape_holds_every_byte()
    {
        var random = new Random(4);
        var data = new byte[700];
        random.NextBytes(data);
        TapeBlock[] tape = [.. TapeBlock.Loader("loader", 23999, 1, 51200), new(1, data, ThenStop: true), new(0xFF, [0]), new(0x41, [.. Enumerable.Repeat((byte)255, 90)])];
        var heard = Listen(TapeFile.ToWav(tape)).SelectMany(b => new[] { (byte)b.Length, (byte)(b.Length >> 8) }.Concat(b));
        Assert.Equal(TapeFile.ToTap(tape), heard);
    }

    [Fact]
    public void The_app_builds_a_game_without_its_window()
    {
        var folder = Directory.CreateTempSubdirectory("studio").FullName;
        var project = Path.Combine(SoundTests.Root(), "samples", "test-room.json");
        Assert.Equal(0, Studio.App.Program.Build(project, folder));
        Assert.Contains("Built", File.ReadAllText(Path.Combine(folder, "build.log")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(folder, "game.tap")),
            Listen(File.ReadAllBytes(Path.Combine(folder, "game.wav"))).SelectMany(b => new[] { (byte)b.Length, (byte)(b.Length >> 8) }.Concat(b)));
        Assert.Equal(2, Studio.App.Program.Build(Path.Combine(folder, "missing.json"), folder));
    }
}
