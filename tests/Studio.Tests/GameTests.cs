using System.Security.Cryptography;
using Studio.App;
using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

/// <summary>Games of several levels: saving, packing, memory banks and the editor's level list.</summary>
public class GameTests
{
    private static string Temporary() => Directory.CreateTempSubdirectory("studio").FullName;

    [Fact]
    public void Levels_are_saved_with_each_tune_once()
    {
        var project = DemoProject.Create();
        project.Levels[2].Tune = new Tune(project.Levels[0].Tune!.Name, project.Levels[0].Tune!.Registers, project.Levels[0].Tune!.LoopFrame); // a copy
        project.Levels[1].Tune = project.Levels[3].Tune = null;
        var json = project.ToJson();
        Assert.Equal(2, json.Split("\"data\"").Length - 1); // the title's and one for two levels
        var again = GameProject.FromJson(json);
        Assert.Equal(["THE OLD ROAD", "THE DEEP CAVES", "THE CASTLE", "THE HORNED KING"], again.Levels.Select(l => l.Name));
        Assert.Same(again.Levels[0].Tune, again.Levels[2].Tune);
        Assert.Null(again.Levels[1].Tune);
        Assert.Equal(json, again.ToJson());
    }

    [Fact]
    public void Version_5_files_open_as_one_level()
    {
        var old = GameProject.FromJson(LevelTests.Version5());
        var level = Assert.Single(old.Levels);
        Assert.Equal("Into the Ruins", level.Tune!.Name);
        Assert.Equal((128, 29), (level.Map.Columns, level.Enemies.Count));
        Assert.Equal(old.ToJson(), GameProject.FromJson(old.ToJson()).ToJson());
    }

    [Theory]
    [InlineData("\"tune\": 1", "\"tune\": 9")]
    [InlineData("\"tune\": 1", "\"tune\": -1")]
    [InlineData("\"levels\"", "\"nothing\"")]
    [InlineData("\"start\": [\n        3,", "\"start\": [\n        300,")]
    public void Bad_levels_are_rejected(string good, string bad)
    {
        var json = DemoProject.Create().ToJson().ReplaceLineEndings("\n");
        Assert.Contains(good, json);
        Assert.Throws<InvalidDataException>(() => GameProject.FromJson(json.Replace(good, bad)));
    }

    [Fact]
    public void Packing_matches_the_original_zx0_tool()
    {
        var data = File.ReadAllBytes(Path.Combine(SoundTests.Root(), "tests", "data", "physics-maze.json"))[..9000];
        // From "zx0 -q", version 2.2
        Assert.Equal("98832EBF60261D114F1B8A6F5498C0930A6021844B80528B4EA1DD35F076EF4D", Convert.ToHexString(SHA256.HashData(Zx0.Pack(data).Bytes)));
    }

    public static TheoryData<int, int> Shapes => new() { { 1, 256 }, { 2, 1 }, { 3, 2 }, { 700, 2 }, { 5000, 3 }, { 5000, 256 }, { 9000, 1 } };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Packed_data_unpacks_over_itself(int size, int values)
    {
        var random = new Random(size + values);
        var data = Enumerable.Range(0, size).Select(_ => (byte)random.Next(values)).ToArray();
        var packed = Zx0.Pack(data);
        Assert.Equal(data, Zx0.Unpack(packed.Bytes));
        // As the Spectrum does it: the packed bytes end Delta after the unpacked ones will.
        var memory = new byte[Math.Max(size + packed.Delta, packed.Bytes.Length)];
        var start = size + packed.Delta - packed.Bytes.Length;
        if (start < 0) return; // too random to shrink: the build refuses such a level
        packed.Bytes.CopyTo(memory, start);
        Assert.Equal(data, UnpackInPlace(memory, start, size));
    }

    /// <summary>Unpacks with the writes going to the same memory as the reads.</summary>
    private static byte[] UnpackInPlace(byte[] memory, int read, int size)
    {
        var (write, last, mask, bits, back) = (0, 1, 0, 0, false);
        int Bit()
        {
            if (back) { back = false; return memory[read - 1] & 1; }
            if ((mask >>= 1) == 0) (mask, bits) = (128, memory[read++]);
            return (bits & mask) != 0 ? 1 : 0;
        }
        int Gamma(int flip) { var v = 1; while (Bit() == 0) v = v << 1 | Bit() ^ flip; return v; }
        void Copy(int n) { for (; n > 0; n--, write++) memory[write] = memory[write - last]; }
        while (true)
        {
            for (var n = Gamma(0); n > 0; n--) memory[write++] = memory[read++];
            if (Bit() == 0) { Copy(Gamma(0)); if (Bit() == 0) continue; }
            do
            {
                var high = Gamma(1);
                if (high == 256) { Assert.Equal(size, write); return memory[..size]; }
                last = high * 128 - (memory[read++] >> 1);
                back = true;
                Copy(Gamma(0) + 1);
            } while (Bit() == 1);
        }
    }

    [Fact]
    public void Damaged_packed_data_is_refused()
    {
        var packed = Zx0.Pack([.. Enumerable.Range(0, 400).Select(i => (byte)(i / 7))]).Bytes;
        Assert.Throws<InvalidDataException>(() => Zx0.Unpack(packed[..^3]));
    }

    [Fact]
    public void Banks_are_shared_out_without_overlaps()
    {
        var random = new Random(5);
        var packer = new BankPacker();
        int[] tunes = [9000, 9000, 5000], levels = [.. Enumerable.Range(0, 14).Select(_ => random.Next(1000, 5000))];
        var places = packer.Place(tunes, BankPacker.MusicBanks)!.Zip(tunes).Concat(packer.Place(levels, BankPacker.LevelBanks)!.Zip(levels)).ToList();
        Assert.Equal(tunes.Sum() + levels.Sum(), packer.Used);
        Assert.All(places.Take(3), p => Assert.Contains(p.First.Bank, new[] { 4, 6 }));
        foreach (var bank in places.GroupBy(p => p.First.Bank))
        {
            var at = EngineFormat.BankAddress;
            foreach (var (place, size) in bank.OrderBy(p => p.First.Address))
            {
                Assert.Equal(at, place.Address);
                at += size;
            }
            Assert.True(at <= 0x10000);
        }
        Assert.Null(packer.Place([EngineFormat.BankSize], BankPacker.MusicBanks));
    }

    /// <summary>The largest game the format allows must still leave room for the engine's own tables.</summary>
    [Fact]
    public void Sixteen_levels_with_a_tune_each_can_be_built()
    {
        var project = DemoProject.Create();
        var gem = (byte)project.Tiles.FindIndex(t => t.Name == "Gem");
        while (project.Levels.Count < GameProject.MaxLevels) project.Levels.Add(project.Levels[project.Levels.Count % 4].Copy());
        for (var i = 0; i < project.Levels.Count; i++)
        {
            var registers = new byte[100 * 14];
            for (var f = 0; f < 100; f++) registers[f * 14] = (byte)(i * 8 + f);
            (project.Levels[i].Tune, project.Levels[i].Name) = (new Tune($"Tune {i}", registers, 0), $"LEVEL {i + 1}");
        }
        for (var c = 0; project.Levels[0].Map is var map && c < 55; c++) map[c, 1] = gem;
        var result = GameBuilder.Build(project, Temporary());
        Assert.True(result.Success, string.Join('\n', result.Messages));
        Assert.Contains(result.Messages, m => m.StartsWith("Level 16: Packed"));
    }

    [Fact]
    public void A_problem_in_a_later_level_names_it()
    {
        var project = DemoProject.Create();
        project.Levels[1].Map[0, 5] = (byte)project.Tiles.FindIndex(t => t.Name == "Ladder");
        var result = GameBuilder.Build(project, Temporary());
        Assert.False(result.Success);
        Assert.StartsWith("Level 2: Ladders", result.Messages[^1]);
        Assert.Contains(new EditorSession(project).Problems, p => p.Message.StartsWith("Level 2: Ladders"));
    }

    [Fact]
    public void The_level_list_can_be_changed_and_undone()
    {
        var session = new EditorSession(DemoProject.Create());
        string[] Names() => [.. session.Project.Levels.Select(l => l.Name)];
        var before = session.Project.ToJson();
        session.SelectLevel(1);
        session.AddLevel(copySelected: true);
        Assert.Equal(["THE OLD ROAD", "THE DEEP CAVES", "THE DEEP CAVES COPY", "THE CASTLE", "THE HORNED KING"], Names());
        Assert.Equal(2, session.SelectedLevel);
        session.Edit(() => session.Level.Map[5, 5] = 1);
        Assert.NotEqual(1, session.Project.Levels[1].Map[5, 5]); // a copy, not the same level
        session.MoveLevel(1);
        Assert.Equal((3, "THE DEEP CAVES COPY"), (session.SelectedLevel, Names()[3]));
        session.MoveLevel(1);
        session.MoveLevel(1); // already last
        session.DeleteLevel();
        Assert.Equal((3, 4), (session.SelectedLevel, session.Project.Levels.Count));
        session.SelectLevel(0);
        while (session.CanUndo) session.Undo();
        Assert.Equal(before, session.Project.ToJson());
        Assert.Equal(1, session.SelectedLevel); // where the first change was made
        session.AddLevel(copySelected: false);
        Assert.Equal((64, 0), (session.Level.Map.Columns, session.Level.Enemies.Count));
        while (session.Project.Levels.Count > 1) session.DeleteLevel();
        session.DeleteLevel();
        Assert.Single(session.Project.Levels);
    }

    [Fact]
    public void Deleting_a_sprite_cleans_up_every_level()
    {
        var session = new EditorSession(DemoProject.Create());
        session.SelectSprite(2);
        session.DeleteSprite();
        Assert.All(session.Project.Levels.SelectMany(l => l.Enemies), e => Assert.True(session.Project.Sprites[e.Sprite].IsFoe));
        GameProject.FromJson(session.Project.ToJson());
    }
}
