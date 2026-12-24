using System.Globalization;

namespace Studio.Core.Model;

/// <summary>What makes a sound during play. A later one here takes over from an earlier one, never the reverse.</summary>
public enum SoundEvent { Jump, Slash, Crumble, HitEnemy, Pickup, BeatEnemy, Hurt, LoseLife, Complete, GameOver }

/// <summary>One twenty-fifth of a second of an effect. Tone and noise are sound chip periods, 0 for none.</summary>
public readonly record struct SoundStep(int Tone, int Volume, int Noise)
{
    public const int MaxSteps = 32, MaxTone = 4095, MaxVolume = 15, MaxNoise = 31;

    public bool IsSilent => Volume == 0 || (Tone == 0 && Noise == 0);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Tone},{Volume},{Noise}");

    public static SoundStep Parse(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 3) throw new InvalidDataException($"'{text}' is not a sound step.");
        int Number(int index, int most) =>
            int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value <= most
                ? value : throw new InvalidDataException($"The sound step '{text}' is out of range.");
        return new SoundStep(Number(0, MaxTone), Number(1, MaxVolume), Number(2, MaxNoise));
    }
}

/// <summary>Music as the sound chip hears it: its registers on every fiftieth of a second, at the Spectrum's pitch.</summary>
public sealed class Tune
{
    public const int RegisterCount = 14, FramesPerSecond = 50, MaxFrames = 10 * 60 * FramesPerSecond;
    /// <summary>In register 13: do not restart the envelope on this frame.</summary>
    public const byte NoEnvelope = 0xFF;
    private static readonly byte[] Used = [0xFF, 0x0F, 0xFF, 0x0F, 0xFF, 0x0F, 0x1F, 0x3F, 0x1F, 0x1F, 0x1F, 0xFF, 0xFF, 0x0F];

    public Tune(string name, byte[] registers, int loopFrame)
    {
        if (registers.Length == 0 || registers.Length % RegisterCount != 0) throw new InvalidDataException($"The tune '{name}' is empty or damaged.");
        if (registers.Length / RegisterCount > MaxFrames) throw new InvalidDataException($"The tune '{name}' is longer than 10 minutes.");
        if (loopFrame < 0 || loopFrame >= registers.Length / RegisterCount) throw new InvalidDataException($"The tune '{name}' repeats from beyond its end.");
        (Name, LoopFrame, Registers) = (name, loopFrame, (byte[])registers.Clone());
        for (var i = 0; i < Registers.Length; i++)
            if (i % RegisterCount != 13 || Registers[i] != NoEnvelope) Registers[i] &= Used[i % RegisterCount];
    }

    public string Name { get; }
    public int LoopFrame { get; }
    /// <summary>14 bytes a frame.</summary>
    public byte[] Registers { get; }
    /// <summary>The tune as stored in a project. Kept because every edit saves an undo copy.</summary>
    internal string? Stored { get; set; }
    public int Frames => Registers.Length / RegisterCount;
    public double Seconds => Frames / (double)FramesPerSecond;

    /// <summary>Tunes that are copies of each other, such as one imported for two levels.</summary>
    public static readonly IEqualityComparer<Tune> SameSound = EqualityComparer<Tune>.Create(
        (a, b) => ReferenceEquals(a, b) || a is not null && b is not null && a.Name == b.Name && a.LoopFrame == b.LoopFrame && a.Registers.AsSpan().SequenceEqual(b.Registers),
        t => HashCode.Combine(t.Name, t.LoopFrame, t.Frames));

    public ReadOnlySpan<byte> Frame(int index) => Registers.AsSpan(index * RegisterCount, RegisterCount);
}
