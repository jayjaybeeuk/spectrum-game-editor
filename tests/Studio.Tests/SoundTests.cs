using System.Buffers.Binary;
using System.Text;
using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

public class SoundTests
{
    private static byte[] Registers(int frames, int seed = 1)
    {
        var random = new Random(seed);
        var data = new byte[frames * Tune.RegisterCount];
        random.NextBytes(data);
        for (var f = 0; f < frames; f++) if (f % 3 != 0) data[f * 14 + 13] = Tune.NoEnvelope;
        return new Tune("x", data, 0).Registers; // without the bits the chip does not have
    }

    private static byte[] Ym(byte[] registers, int clock = TuneImporter.SpectrumClock, bool interleaved = true, int rate = 50, int loop = 0, string kind = "YM6!")
    {
        var frames = registers.Length / 14;
        using var file = new MemoryStream();
        void Number(long value, int bytes) { for (var i = bytes - 1; i >= 0; i--) file.WriteByte((byte)(value >> i * 8)); }
        file.Write(Encoding.ASCII.GetBytes(kind + "LeOnArD!"));
        Number(frames, 4); Number(interleaved ? 1 : 0, 4); Number(1, 2); Number(clock, 4); Number(rate, 2); Number(loop, 4); Number(0, 2);
        Number(5, 4); file.Write(new byte[5]); // a drum sample to skip
        file.Write("My tune\0Me\0Hello\0"u8);
        for (var i = 0; i < frames * 16; i++)
        {
            var (f, r) = interleaved ? (i % frames, i / frames) : (i / 16, i % 16);
            file.WriteByte(r < 14 ? registers[f * 14 + r] : (byte)0);
        }
        file.Write("End!"u8);
        return file.ToArray();
    }

    [Theory]
    [InlineData(true, "YM6!")]
    [InlineData(false, "YM5!")]
    public void Ym5_and_ym6_files_are_read(bool interleaved, string kind)
    {
        var registers = Registers(70);
        var tune = TuneImporter.Import(Ym(registers, interleaved: interleaved, loop: 9, kind: kind), "file");
        Assert.Equal(("My tune", 9, 70), (tune.Name, tune.LoopFrame, tune.Frames));
        Assert.Equal(registers, tune.Registers);
    }

    [Fact]
    public void Ym3_and_psg_files_are_read()
    {
        var registers = Registers(40);
        for (var f = 0; f < 40; f++) registers[f * 14 + 1] = registers[f * 14 + 3] = registers[f * 14 + 5] = 0; // small enough to scale
        var columns = Enumerable.Range(0, 14).SelectMany(r => Enumerable.Range(0, 40).Select(f => registers[f * 14 + r])).ToArray();
        var tune = TuneImporter.Import([.. "YM3b"u8, .. columns, 0, 0, 0, 7], "file");
        Assert.Equal(("file", 7, 40), (tune.Name, tune.LoopFrame, tune.Frames));
        Assert.Equal((byte)Math.Round(registers[0] * 1.7734 / 2), tune.Registers[0]);

        byte[] psg = [.. "PSG\x1A"u8, .. new byte[12], 0xFF, 0, 100, 7, 0x3E, 13, 8, 0xFF, 0xFE, 1, 0xFF, 0, 50, 0xFD];
        tune = TuneImporter.Import(psg, "file");
        Assert.Equal(7, tune.Frames); // FF, FF, four for FE 1, FF
        Assert.Equal((100, 0x3E, 8), (tune.Frame(0)[0], tune.Frame(0)[7], tune.Frame(0)[13]));
        Assert.Equal((100, Tune.NoEnvelope), (tune.Frame(5)[0], tune.Frame(5)[13]));
        Assert.Equal(50, tune.Frame(6)[0]);
    }

    [Fact]
    public void Other_chip_speeds_keep_their_pitch()
    {
        var registers = new byte[14];
        (registers[0], registers[1]) = (0x1C, 0x01); // 440 Hz at 2 MHz
        var tune = TuneImporter.Import(Ym(registers, clock: 2_000_000), "file");
        Assert.Equal(440, SoundCompiler.ToneHertz(tune.Registers[0] | tune.Registers[1] << 8), 2.0);
    }

    [Fact]
    public void Bad_music_files_are_explained()
    {
        var good = Ym(Registers(30));
        Assert.Contains("not a YM or PSG", Assert.Throws<InvalidDataException>(() => TuneImporter.Import("RIFFxxxx"u8.ToArray(), "f")).Message);
        Assert.Contains("Export it at 50", Assert.Throws<InvalidDataException>(() => TuneImporter.Import(Ym(Registers(3), rate: 60), "f")).Message);
        for (var length = 0; length < good.Length - 4; length += 7)
            Assert.Throws<InvalidDataException>(() => TuneImporter.Import(good[..length], "f"));
    }

    /// <summary>Writes one -lh5- block with fixed codes, and copies where the data repeats.</summary>
    internal static byte[] Lha(byte[] data)
    {
        var bits = new List<bool>();
        void Put(int value, int count) { for (var i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) != 0); }
        var symbols = new List<(int Symbol, int Back)>();
        for (var at = 0; at < data.Length;)
        {
            var (best, from) = (0, 0);
            for (var back = 1; back <= Math.Min(at, 300); back++)
            {
                var n = 0;
                while (n < 250 && at + n < data.Length && data[at + n] == data[at + n - back]) n++;
                if (n > best) (best, from) = (n, back);
            }
            if (best >= 3) { symbols.Add((253 + best, from - 1)); at += best; }
            else symbols.Add((data[at++], -1));
        }
        Put(symbols.Count, 16);
        // Code tables must be complete: two short codes, then the rest one bit longer.
        void Code(int symbol, int longBits) { if (symbol < 2) Put(symbol, longBits - 1); else Put(symbol + 2, longBits); }
        Put(12, 5);                         // lengths of lengths: only 10 and 11 are used, meaning 8 and 9 bits
        for (var i = 0; i < 3; i++) Put(0, 3);
        Put(3, 2);                          // skips three more
        for (var i = 6; i < 10; i++) Put(0, 3);
        Put(1, 3); Put(1, 3);
        Put(510, 9);
        for (var i = 0; i < 510; i++) Put(i < 2 ? 0 : 1, 1);
        Put(14, 4);
        for (var i = 0; i < 14; i++) Put(i < 2 ? 3 : 4, 3);
        foreach (var (symbol, back) in symbols)
        {
            Code(symbol, 9);
            if (back < 0) continue;
            var size = back == 0 ? 0 : (int)Math.Log2(back) + 1;
            Code(size, 4);
            if (size > 1) Put(back - (1 << size - 1), size - 1);
        }
        while (bits.Count % 8 != 0) bits.Add(false);
        var packed = bits.Chunk(8).Select(b => (byte)b.Aggregate(0, (v, bit) => v << 1 | (bit ? 1 : 0))).ToArray();
        var name = "a.ym"u8;
        var header = new byte[22 + name.Length + 2];
        (header[0], header[20], header[21]) = ((byte)(header.Length - 2), 0, (byte)name.Length);
        "-lh5-"u8.CopyTo(header.AsSpan(2));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(7), packed.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(11), data.Length);
        header[19] = 0x20;
        name.CopyTo(header.AsSpan(22));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(22 + name.Length), LhaFile.Crc(data));
        header[1] = (byte)header.Skip(2).Sum(b => b);
        return [.. header, .. packed, 0];
    }

    [Fact]
    public void Packed_ym_files_are_read()
    {
        var registers = Registers(20).Concat(new byte[14 * 60]).Concat(Registers(20)).ToArray();
        var packed = Lha(Ym(registers));
        if (Environment.GetEnvironmentVariable("STUDIO_LHA") is { } path) File.WriteAllBytes(path, packed);
        Assert.Equal(registers, TuneImporter.Import(packed, "file").Registers);
        packed[60] ^= 0x10;
        Assert.Throws<InvalidDataException>(() => TuneImporter.Import(packed, "file"));
    }

    [Fact]
    public void Demo_music_comes_from_the_sample_files()
    {
        var demo = DemoProject.Create();
        foreach (var (tune, name) in new[] { (demo.TitleTune!, "title.ym"), (demo.Levels[0].Tune!, "level.ym"), (demo.Levels[1].Tune!, "caves.ym") })
        {
            var file = TuneImporter.Import(Path.Combine(Root(), "samples", "music", name));
            Assert.Equal(file.Registers, tune.Registers);
            Assert.Equal((file.Name, file.LoopFrame), (tune.Name, tune.LoopFrame));
        }
    }

    internal static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "env.sh"))) folder = folder.Parent!;
        return folder.FullName;
    }

    /// <summary>Plays packed music the way the engine does.</summary>
    private static List<byte[]> Unpack(byte[] music, int frames)
    {
        int[] first = [0, 2, 4, 8, 9, 10], other = [1, 3, 5, 6, 7, 11, 12, 13];
        var state = new byte[14];
        state[7] = 0x3F;
        var (at, left, back) = (0, 0, 0);
        var result = new List<byte[]>();
        while (result.Count < frames)
        {
            state[13] = Tune.NoEnvelope;
            while (left == 0 && music[at] >= 0x80)
            {
                var target = (music[at + 1] | music[at + 2] << 8) - EngineFormat.BankAddress;
                if (music[at] == 0xFF) { at = target; continue; }
                (left, back, at) = (music[at] & 0x7F, at + 3, target);
            }
            Assert.True(music[at] < 0x80, "a repeat inside a repeat");
            var mask = music[at++];
            for (var i = 0; i < 6; i++) if ((mask >> i & 1) != 0) state[first[i]] = music[at++];
            if ((mask & 0x40) != 0)
            {
                mask = music[at++];
                for (var i = 0; i < 8; i++) if ((mask >> i & 1) != 0) state[other[i]] = music[at++];
            }
            if (left > 0 && --left == 0) at = back;
            result.Add([.. state]);
        }
        return result;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(299)]
    public void Packed_music_plays_back_exactly_and_repeats(int loop)
    {
        var part = Registers(100);
        var tune = new Tune("x", [.. part, .. part, .. Registers(60, 2), .. part[..(40 * 14)]], loop);
        var packed = SoundCompiler.Pack(tune);
        Assert.True(packed.Length < tune.Registers.Length * 0.65);
        var played = Unpack(packed, 700);
        for (var f = 0; f < played.Count; f++)
            Assert.Equal(tune.Frame(f < tune.Frames ? f : loop + (f - tune.Frames) % (tune.Frames - loop)).ToArray(), played[f]);
    }

    [Fact]
    public void A_packed_tune_can_be_put_anywhere()
    {
        var tune = DemoProject.Create().TitleTune!;
        var (low, high) = (SoundCompiler.Pack(tune, 0xC000), SoundCompiler.Pack(tune, 0xC123));
        Assert.Equal(SoundCompiler.PackedSize(tune), low.Length);
        int Loop(byte[] packed) => packed[^2] | packed[^1] << 8;
        Assert.Equal(0x123, Loop(high) - Loop(low));
        Array.Clear(low); // the caller's own copy
        Assert.Equal(high, SoundCompiler.Pack(tune, 0xC123));
    }

    [Fact]
    public void Sound_survives_a_save_and_older_files_are_silent()
    {
        var project = DemoProject.Create();
        var again = GameProject.FromJson(project.ToJson());
        Assert.Equal(project.TitleTune!.Registers, again.TitleTune!.Registers);
        Assert.Equal(project.Levels[0].Tune!.LoopFrame, again.Levels[0].Tune!.LoopFrame);
        foreach (var e in Enum.GetValues<SoundEvent>())
        {
            Assert.NotEmpty(project.Effects[e]);
            Assert.Equal(project.Effects[e], again.Effects[e]);
        }
        var old = GameProject.FromJson(LevelTests.Version5().Replace("\"version\": 5", "\"version\": 4")
            .Replace("\"effects\"", "\"a\"").Replace("\"titleTune\"", "\"b\"").Replace("\"levelTune\"", "\"c\""));
        Assert.Null(old.Levels[0].Tune);
        Assert.All(old.Effects.Values, Assert.Empty);
    }

    [Theory]
    [InlineData("400,11,0", "4096,11,0")]
    [InlineData("400,11,0", "400,16,0")]
    [InlineData("400,11,0", "400,11")]
    [InlineData("\"Jump\": \"4", "\"Leap\": \"4")]
    [InlineData("\"loop\": 0", "\"loop\": 99999")]
    [InlineData("\"data\": \"", "\"data\": \"!")]
    public void Bad_sound_is_rejected(string good, string bad)
    {
        var json = DemoProject.Create().ToJson();
        Assert.Contains(good, json);
        Assert.Throws<InvalidDataException>(() => GameProject.FromJson(json.Replace(good, bad)));
    }

    [Fact]
    public void Sound_that_does_not_fit_stops_the_build_or_is_cut_with_a_message()
    {
        var project = DemoProject.Create();
        project.Levels[0].Tune = new Tune("Noise", Registers(3000), 0);
        Assert.Contains("a 128K bank holds", SoundCompiler.Compile(project).Problem);

        // A title tune of nothing but short notes: the 48K version is cut, the 128K one is not
        var registers = new byte[6000 * 14];
        for (var f = 0; f < 6000; f++) (registers[f * 14], registers[f * 14 + 7], registers[f * 14 + 8], registers[f * 14 + 13]) = ((byte)(60 + f / 2 % 23 * 8), 0x3E, 15, Tune.NoEnvelope);
        project = DemoProject.Create();
        project.TitleTune = new Tune("Long", registers, 0);
        var sound = SoundCompiler.Compile(project);
        Assert.Null(sound.Problem);
        Assert.Contains(sound.Messages, m => m.Contains("has room for the first"));
    }

    [Fact]
    public void Previews_sound_at_the_right_pitch()
    {
        static double Hertz(byte[] wav)
        {
            var samples = Enumerable.Range(0, (wav.Length - 44) / 2).Select(i => BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + i * 2)) > 1500).ToArray();
            return samples.Zip(samples.Skip(1)).Count(p => !p.First && p.Second) / (samples.Length / (double)SoundPreview.SampleRate);
        }
        var registers = new byte[100 * 14];
        for (var f = 0; f < 100; f++) (registers[f * 14], registers[f * 14 + 7], registers[f * 14 + 8], registers[f * 14 + 13]) = (252, 0x3E, 15, Tune.NoEnvelope);
        var tune = new Tune("A", registers, 0);
        Assert.Equal(440, Hertz(SoundPreview.ForAy(tune)), 3.0);
        Assert.Equal(440, Hertz(SoundPreview.ForBeeper(tune)), 3.0);
        Assert.Equal(440, Hertz(SoundPreview.ForAy(Enumerable.Repeat(new SoundStep(252, 15, 0), 25).ToList())), 5.0);
        Assert.NotEmpty(SoundPreview.ForBeeper([new SoundStep(252, 15, 5)]));
    }
}
