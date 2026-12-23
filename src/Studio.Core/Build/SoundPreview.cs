using System.Buffers.Binary;
using Studio.Core.Model;

namespace Studio.Core.Build;

/// <summary>Turns tunes and effects into WAV files that sound roughly as they will on a Spectrum.</summary>
public static class SoundPreview
{
    public const int SampleRate = 44100;
    private const int SamplesPerFrame = SampleRate / 50;
    // The chip's sixteen volumes, each about three decibels apart.
    private static readonly double[] Levels = Enumerable.Range(0, 16).Select(v => v == 0 ? 0 : Math.Pow(2, (v - 15) / 2.0)).ToArray();

    public static byte[] ForAy(Tune tune)
    {
        var chip = new Chip();
        var sound = new List<short>(tune.Frames * SamplesPerFrame);
        for (var f = 0; f < tune.Frames; f++) chip.Play(tune.Frame(f), sound);
        return Wav(sound);
    }

    public static byte[] ForAy(IReadOnlyList<SoundStep> effect)
    {
        var chip = new Chip();
        var sound = new List<short>();
        foreach (var step in effect)
        {
            byte[] frame = [0, 0, 0, 0, (byte)step.Tone, (byte)(step.Tone >> 8), (byte)step.Noise,
                (byte)(0x3F & ~(step.Tone > 0 ? 4 : 0) & ~(step.Noise > 0 ? 32 : 0)), 0, 0, (byte)step.Volume, 0, 0, Tune.NoEnvelope];
            chip.Play(frame, sound);
            chip.Play(frame, sound);
        }
        return Wav(sound);
    }

    public static byte[] ForBeeper(Tune tune)
    {
        var sound = new List<short>();
        double high = 0, low = 0;
        var random = new Random(1);
        foreach (var row in SoundCompiler.BeeperRows(tune).Rows)
            for (var i = 0; i < row.Frames * SamplesPerFrame; i++)
            {
                if (row.Drum && i < SamplesPerFrame) { sound.Add((short)(random.Next(2) * 7000)); continue; }
                high += row.High == 0 ? 0 : SoundCompiler.NoteHertz(row.High) / SampleRate;
                low += row.Low == 0 ? 0 : SoundCompiler.NoteHertz(row.Low) / SampleRate;
                sound.Add((short)(((int)(high * 2) & 1) * 3500 + ((int)(low * 2) & 1) * 3500));
            }
        return Wav(sound);
    }

    /// <summary>During play the beeper only sounds in the time drawing leaves, about a fifth of each step.</summary>
    public static byte[] ForBeeper(IReadOnlyList<SoundStep> effect)
    {
        var sound = new List<short>();
        var random = new Random(1);
        double phase = 0;
        foreach (var step in effect)
            for (var i = 0; i < 2 * SamplesPerFrame; i++)
            {
                phase += SoundCompiler.ToneHertz(step.Tone) / SampleRate;
                var on = i > 2 * SamplesPerFrame * 4 / 5 && !step.IsSilent && (step.Noise > 0 ? random.Next(2) : (int)(phase * 2) & 1) == 1;
                sound.Add((short)(on ? 7000 : 0));
            }
        return Wav(sound);
    }

    private static byte[] Wav(List<short> sound)
    {
        var file = new byte[44 + sound.Count * 2];
        "RIFF"u8.CopyTo(file);
        "WAVEfmt "u8.CopyTo(file.AsSpan(8));
        "data"u8.CopyTo(file.AsSpan(36));
        void Number(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
        Number(4, file.Length - 8);
        Number(16, 16);
        Number(20, 1 | 1 << 16);          // PCM, one channel
        Number(24, SampleRate);
        Number(28, SampleRate * 2);
        Number(32, 2 | 16 << 16);         // two bytes a sample
        Number(40, sound.Count * 2);
        for (var i = 0; i < sound.Count; i++) BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(44 + i * 2), sound[i]);
        return file;
    }

    /// <summary>An AY-3-8912, stepped at an eighth of its clock.</summary>
    private sealed class Chip
    {
        private const double TicksPerSample = TuneImporter.SpectrumClock / 8.0 / SampleRate;
        private readonly int[] _tone = new int[3];
        private readonly bool[] _high = new bool[3];
        private int _noise, _random = 1, _envelope, _shape;
        private int _position = 32; // of 32 envelope steps
        private double _ticks;

        private int EnvelopeLevel()
        {
            // Continue, attack, alternate, hold
            var (c, a, l, h) = ((_shape & 8) != 0, (_shape & 4) != 0, (_shape & 2) != 0, (_shape & 1) != 0);
            var (turn, step) = (_position >> 4, _position & 15);
            if (turn == 0) return a ? step : 15 - step;
            if (!c) return 0;
            if (h) return a != l ? 15 : 0;
            return a != (l && (turn & 1) == 1) ? step : 15 - step;
        }

        public void Play(ReadOnlySpan<byte> r, List<short> sound)
        {
            if (r[13] != Tune.NoEnvelope) (_shape, _position, _envelope) = (r[13], 0, 0);
            var noisePeriod = Math.Max(1, r[6] & 31);
            var envelopePeriod = Math.Max(1, r[11] | r[12] << 8);
            for (var i = 0; i < SamplesPerFrame; i++)
            {
                double total = 0;
                var count = 0;
                for (_ticks += TicksPerSample; _ticks >= 1; _ticks--, count++)
                {
                    for (var c = 0; c < 3; c++)
                        if (++_tone[c] >= Math.Max(1, r[c * 2] | r[c * 2 + 1] << 8)) (_tone[c], _high[c]) = (0, !_high[c]);
                    if (++_noise >= noisePeriod * 2) (_noise, _random) = (0, _random >> 1 | ((_random ^ _random >> 3) & 1) << 16);
                    if (++_envelope >= envelopePeriod * 2)
                    {
                        _envelope = 0;
                        if (++_position == 64) _position = 32;
                    }
                    for (var c = 0; c < 3; c++)
                        if ((_high[c] || (r[7] >> c & 1) != 0) && ((_random & 1) != 0 || (r[7] >> 3 + c & 1) != 0))
                            total += Levels[(r[8 + c] & 16) != 0 ? EnvelopeLevel() : r[8 + c] & 15];
                }
                sound.Add((short)(total / Math.Max(1, count) * 7000));
            }
        }
    }
}
