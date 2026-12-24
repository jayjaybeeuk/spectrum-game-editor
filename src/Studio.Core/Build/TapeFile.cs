using System.Text;

namespace Studio.Core.Build;

/// <summary>One block of a tape. The flag comes first and tells the loader what the block is.</summary>
/// <param name="ThenStop">A 48K needs nothing more until the player asks, so tape players that can should stop.</param>
public sealed record TapeBlock(byte Flag, byte[] Data, bool ThenStop = false)
{
    private const byte HeaderFlag = 0, DataFlag = 0xFF;
    private const int BasicFile = 0, CodeFile = 3;

    /// <summary>A header and its data, as SAVE makes them. The last two values are what LOAD needs for that kind of file.</summary>
    private static TapeBlock[] File(int kind, string name, byte[] data, int first, int second)
    {
        var header = new DataBlock(0);
        header.Bytes(kind);
        header.Bytes(Encoding.ASCII.GetBytes(name.PadRight(10)[..10]));
        foreach (var value in new[] { data.Length, first, second }) header.Word(value);
        return [new(HeaderFlag, header.ToArray()), new(DataFlag, data)];
    }

    public static TapeBlock[] Code(string name, byte[] data, int address) => File(CodeFile, name, data, address, 32768);

    /// <summary>A program that starts itself: 10 CLEAR "clear": LOAD ""CODE (as often as asked): RANDOMIZE USR "start"</summary>
    public static TapeBlock[] Loader(string name, int clear, int loads, int start)
    {
        const byte Clear = 0xFD, Val = 0xB0, Load = 0xEF, Code = 0xAF, Randomize = 0xF9, Usr = 0xC0, Quote = (byte)'"', Colon = (byte)':', Enter = 13;
        byte[] Text(int value) => [Quote, .. Encoding.ASCII.GetBytes(value.ToString()), Quote];
        byte[] line = [Clear, Val, .. Text(clear), Colon,
            .. Enumerable.Repeat(new byte[] { Load, Quote, Quote, Code, Colon }, loads).SelectMany(b => b),
            Randomize, Usr, Val, .. Text(start), Enter];
        byte[] program = [0, 10, (byte)line.Length, (byte)(line.Length >> 8), .. line];
        return File(BasicFile, name, program, 10, program.Length);
    }
}

public static class TapeFile
{
    private static byte[] Wrap(TapeBlock block)
    {
        var size = block.Data.Length + 2;
        var check = block.Data.Aggregate(block.Flag, (sum, value) => (byte)(sum ^ value));
        return [(byte)size, (byte)(size >> 8), block.Flag, .. block.Data, check];
    }

    public static byte[] ToTap(IEnumerable<TapeBlock> blocks) => [.. blocks.SelectMany(Wrap)];

    /// <summary>Standard speed blocks (ID 0x10), a title (0x32), and "stop the tape if in 48K mode" (0x2A) where asked.</summary>
    public static byte[] ToTzx(IEnumerable<TapeBlock> blocks, string title)
    {
        using var stream = new MemoryStream();
        stream.Write("ZXTape!"u8);
        stream.Write([0x1A, 1, 20]);
        var text = Encoding.ASCII.GetBytes(title);
        stream.Write([0x32, (byte)(text.Length + 3), 0, 1, 0, (byte)text.Length]);
        stream.Write(text);
        foreach (var block in blocks)
        {
            stream.Write([0x10, 0xE8, 0x03]); // 1000 ms pause
            stream.Write(Wrap(block));
            if (block.ThenStop) stream.Write([0x2A, 0, 0, 0, 0]);
        }
        return stream.ToArray();
    }

    private const int SampleRate = 44100, ClockRate = 3_500_000;

    /// <summary>
    /// The sound of the tape, for a real Spectrum: 8-bit mono, with the timing the ROM's SAVE uses.
    /// Nothing can stop a player here, so there is a longer gap where a 48K wants the tape stopped.
    /// </summary>
    public static byte[] ToWav(IEnumerable<TapeBlock> blocks)
    {
        const byte Low = 0x30, High = 0xD0, Silence = 0x80;
        var sound = new List<byte>();
        var (time, high) = (0L, false);
        void Until(byte level)
        {
            var end = (int)(time * SampleRate / ClockRate);
            while (sound.Count < end) sound.Add(level);
        }
        void Pulse(int length)
        {
            time += length;
            high = !high;
            Until(high ? High : Low);
        }
        void Quiet(double seconds)
        {
            time += (long)(seconds * ClockRate);
            Until(Silence);
        }

        Quiet(0.5);
        foreach (var block in blocks)
        {
            for (var i = block.Flag < 128 ? 8063 : 3223; i > 0; i--) Pulse(2168);
            Pulse(667);
            Pulse(735);
            foreach (var value in Wrap(block).Skip(2))
                for (var bit = 128; bit > 0; bit >>= 1)
                    for (var half = 0; half < 2; half++) Pulse((value & bit) != 0 ? 1710 : 855);
            Pulse(3500); // ends the last bit
            Quiet(block.ThenStop ? 5 : 1);
        }

        using var stream = new MemoryStream(sound.Count + 44);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(sound.Count + 36);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1); // plain samples
        writer.Write((short)1); // one channel
        writer.Write(SampleRate);
        writer.Write(SampleRate);
        writer.Write((short)1);
        writer.Write((short)8);
        writer.Write("data"u8);
        writer.Write(sound.Count);
        writer.Write([.. sound]);
        return stream.ToArray();
    }
}
