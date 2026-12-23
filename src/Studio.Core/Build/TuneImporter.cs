using System.Buffers.Binary;
using System.Text;
using Studio.Core.Model;

namespace Studio.Core.Build;

/// <summary>Reads recordings of the sound chip's registers: YM files, packed or not, and PSG files.</summary>
public static class TuneImporter
{
    public const int SpectrumClock = 1_773_400;
    private const int RegisterCount = Tune.RegisterCount;

    public static Tune Import(string path) => Import(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path));

    public static Tune Import(byte[] file, string fallbackName)
    {
        try
        {
            if (LhaFile.IsLha(file)) file = LhaFile.UnpackFirst(file);
            return Encoding.ASCII.GetString(file, 0, Math.Min(4, file.Length)) switch
            {
                "YM5!" or "YM6!" => ReadYm5(file, fallbackName),
                "YM2!" or "YM3!" => ReadYm3(file.AsSpan(4), 0, 2_000_000, fallbackName),
                "YM3b" => ReadYm3(file.AsSpan(4, file.Length - 8), Number(file, file.Length - 4), 2_000_000, fallbackName),
                "PSG\x1A" => ReadPsg(file, fallbackName),
                _ => throw new InvalidDataException("This is not a YM or PSG file. Export the tune from your tracker as YM or PSG."),
            };
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("The music file is cut short or damaged.", e);
        }
    }

    private static int Number(byte[] file, int at) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at)));

    private static Tune ReadYm3(ReadOnlySpan<byte> data, int loop, int clock, string name)
    {
        var frames = data.Length / RegisterCount;
        var registers = new byte[frames * RegisterCount];
        for (var f = 0; f < frames; f++)
            for (var r = 0; r < RegisterCount; r++) registers[f * RegisterCount + r] = data[r * frames + f];
        return Finish(name, registers, loop, clock);
    }

    private static Tune ReadYm5(byte[] file, string fallbackName)
    {
        const int width = 16; // two more than the chip has, for Atari ST tricks
        if (Encoding.ASCII.GetString(file, 4, 8) != "LeOnArD!") throw new InvalidDataException("The YM file has a damaged header.");
        var (frames, attributes) = (Number(file, 12), Number(file, 16));
        var samples = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(20));
        var (clock, rate, loop) = (Number(file, 22), BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(26)), Number(file, 28));
        if (rate != Tune.FramesPerSecond) throw new InvalidDataException($"The tune runs at {rate} steps a second. Export it at 50.");
        if (frames is < 1 or > Tune.MaxFrames) throw new InvalidDataException("The tune is empty or longer than 10 minutes.");
        var at = 34 + BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(32));
        for (var i = 0; i < samples; i++) at = checked(at + 4 + Number(file, at));
        string Text()
        {
            var end = Array.IndexOf(file, (byte)0, at);
            if (end < 0) throw new ArgumentException("No end of text");
            var text = Encoding.Latin1.GetString(file, at, end - at);
            at = end + 1;
            return text;
        }
        var name = Text().Trim();
        Text();
        Text();
        var data = file.AsSpan(at, frames * width);
        var registers = new byte[frames * RegisterCount];
        for (var f = 0; f < frames; f++)
            for (var r = 0; r < RegisterCount; r++)
                registers[f * RegisterCount + r] = (attributes & 1) != 0 ? data[r * frames + f] : data[f * width + r];
        return Finish(name.Length > 0 ? name : fallbackName, registers, loop < frames ? loop : 0, clock);
    }

    private static Tune ReadPsg(byte[] file, string name)
    {
        // Players that skip the 12 unused bytes of the header exist, so the first frame may come early.
        var at = file.Length > 4 && file[4] == 0xFF ? 4 : 16;
        var now = new byte[RegisterCount];
        (now[7], now[13]) = (0x3F, Tune.NoEnvelope);
        var frames = new List<byte>();
        var started = false;
        void EndFrame()
        {
            if (frames.Count > Tune.MaxFrames * RegisterCount) throw new InvalidDataException("The tune is longer than 10 minutes.");
            if (started) frames.AddRange(now);
            now[13] = Tune.NoEnvelope;
        }
        while (at < file.Length && file[at] != 0xFD)
        {
            var code = file[at++];
            if (code == 0xFF)
            {
                EndFrame();
                started = true;
            }
            else if (code == 0xFE)
            {
                for (var n = file[at++] * 4; n > 0; n--)
                {
                    EndFrame();
                    started = true;
                }
            }
            else if (at < file.Length)
            {
                var value = file[at++];
                if (code < RegisterCount) now[code] = value;
            }
        }
        EndFrame();
        return Finish(name, [.. frames], 0, SpectrumClock);
    }

    /// <summary>Atari and Amstrad chips run at other speeds, so change every period to keep the pitch.</summary>
    private static Tune Finish(string name, byte[] registers, int loop, int clock)
    {
        var tune = new Tune(name.Length > 40 ? name[..40] : name, registers, loop);
        if (clock <= 0 || Math.Abs(clock - SpectrumClock) < SpectrumClock / 200) return tune;
        var scale = (double)SpectrumClock / clock;
        for (var f = 0; f < tune.Frames; f++)
        {
            var frame = tune.Registers.AsSpan(f * RegisterCount, RegisterCount);
            void Scale(Span<byte> r, int low, int high, int most)
            {
                var value = r[low] | (high > 0 ? r[high] << 8 : 0);
                value = Math.Min(most, (int)Math.Round(value * scale));
                r[low] = (byte)value;
                if (high > 0) r[high] = (byte)(value >> 8);
            }
            Scale(frame, 0, 1, 4095);
            Scale(frame, 2, 3, 4095);
            Scale(frame, 4, 5, 4095);
            Scale(frame, 6, 0, 31);
            Scale(frame, 11, 12, 65535);
        }
        return tune;
    }
}

/// <summary>Just enough of LHA to open YM files: the first file in an archive, stored or packed with -lh5-.</summary>
public static class LhaFile
{
    private const int MostBytes = 16 * Tune.MaxFrames + 1_000_000;

    public static bool IsLha(byte[] file) => file.Length > 22 && file[2] == '-' && file[3] == 'l' && file[4] == 'h' && file[6] == '-';

    public static byte[] UnpackFirst(byte[] file)
    {
        var method = (char)file[5];
        var packed = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(7)));
        var size = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(11)));
        if (size > MostBytes) throw new InvalidDataException("The packed music file is too large.");
        int start, crcAt;
        switch (file[20])
        {
            case 0 or 1:
                start = file[0] + 2;
                crcAt = 22 + file[21];
                if (file[20] == 1) // more headers follow, and count as packed data
                    for (var next = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(start - 2)); next != 0;)
                    {
                        (start, packed) = (start + next, packed - next);
                        next = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(start - 2));
                    }
                break;
            case 2:
                start = BinaryPrimitives.ReadUInt16LittleEndian(file);
                crcAt = 21;
                break;
            default: throw new InvalidDataException("The music file is packed in a way that is not supported. Unpack it first.");
        }
        var data = file.AsSpan(start, packed).ToArray();
        var result = method switch
        {
            '0' => data[..size],
            '5' => new Lh5(data).Unpack(size),
            _ => throw new InvalidDataException($"The music file is packed with -lh{method}-, which is not supported. Unpack it first."),
        };
        if (Crc(result) != BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(crcAt)))
            throw new InvalidDataException("The packed music file is damaged.");
        return result;
    }

    public static ushort Crc(ReadOnlySpan<byte> data)
    {
        var crc = 0;
        foreach (var value in data)
        {
            crc ^= value;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xA001 : crc >> 1;
        }
        return (ushort)crc;
    }

    private sealed class Lh5(byte[] data)
    {
        private int _bit;

        private int Bits(int count)
        {
            var value = 0;
            for (; count > 0; count--, _bit++)
                value = value << 1 | (_bit >> 3 < data.Length ? data[_bit >> 3] >> (7 - (_bit & 7)) & 1 : 0);
            if (_bit > data.Length * 8 + 64) throw new InvalidDataException("The packed music file is damaged.");
            return value;
        }

        /// <summary>Canonical Huffman codes, read a bit at a time.</summary>
        private sealed class Codes
        {
            private readonly int[] _count = new int[17];
            private readonly int[] _symbols;
            private readonly int? _only;

            public Codes(int only) => (_only, _symbols) = (only, []);

            public Codes(int[] lengths)
            {
                foreach (var length in lengths) if (length > 0) _count[length]++;
                _symbols = Enumerable.Range(0, lengths.Length).Where(i => lengths[i] > 0).OrderBy(i => lengths[i]).ThenBy(i => i).ToArray();
            }

            public int Read(Lh5 from)
            {
                if (_only is { } only) return only;
                int code = 0, first = 0, index = 0;
                for (var length = 1; length <= 16; length++)
                {
                    code |= from.Bits(1);
                    if (code - first < _count[length]) return _symbols[index + code - first];
                    index += _count[length];
                    first = first + _count[length] << 1;
                    code <<= 1;
                }
                throw new InvalidDataException("The packed music file is damaged.");
            }
        }

        private Codes ReadLengths(int most, int countBits, int gapAt)
        {
            var count = Bits(countBits);
            if (count == 0) return new Codes(Bits(countBits));
            var lengths = new int[Math.Max(most, count)];
            for (var i = 0; i < count;)
            {
                var length = Bits(3);
                if (length == 7) while (Bits(1) == 1) if (++length > 16) throw new InvalidDataException("The packed music file is damaged.");
                lengths[i++] = length;
                if (i == gapAt) i += Bits(2);
            }
            return new Codes(lengths);
        }

        private Codes ReadCharacters(Codes lengthCodes)
        {
            const int most = 510;
            var count = Bits(9);
            if (count == 0) return new Codes(Bits(9));
            var lengths = new int[Math.Max(most, count)];
            for (var i = 0; i < count;)
            {
                var code = lengthCodes.Read(this);
                if (code > 2) lengths[i++] = code - 2;
                else i += code switch { 0 => 1, 1 => Bits(4) + 3, _ => Bits(9) + 20 };
            }
            return new Codes(lengths);
        }

        public byte[] Unpack(int size)
        {
            var result = new byte[size];
            var (at, left) = (0, 0);
            Codes characters = null!, distances = null!;
            while (at < size)
            {
                if (left == 0)
                {
                    left = Bits(16);
                    if (left == 0) left = 65536;
                    characters = ReadCharacters(ReadLengths(19, 5, 3));
                    distances = ReadLengths(14, 4, -1);
                }
                left--;
                var symbol = characters.Read(this);
                if (symbol < 256) { result[at++] = (byte)symbol; continue; }
                var bits = distances.Read(this);
                var back = (bits == 0 ? 0 : (1 << bits - 1) + Bits(bits - 1)) + 1;
                for (var n = symbol - 253; n > 0 && at < size; n--, at++)
                    result[at] = at >= back ? result[at - back] : (byte)' ';
            }
            return result;
        }
    }
}
