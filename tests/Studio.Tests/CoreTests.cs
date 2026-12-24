using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

public class CoreTests
{
    private static Tile MakeTile(byte fill, int ink, int paper = 0, bool bright = false)
    {
        var tile = new Tile { Attribute = new ZxAttribute(ink, paper, bright) };
        Array.Fill(tile.Rows, fill);
        return tile;
    }

    private static GameProject OneLevel(int columns)
    {
        var project = new GameProject();
        project.Levels.Add(new GameLevel { Map = new TileMap(columns) });
        return project;
    }

    [Fact]
    public void Pairs_hold_both_tiles_shifted_together()
    {
        var project = OneLevel(26);
        project.Tiles.Add(MakeTile(0b10110011, 7));
        project.Tiles.Add(MakeTile(0b01011101, 7));
        project.Levels[0].Map[1, 0] = 1;
        var level = LevelCompiler.Compile(project, project.Levels[0]);

        var pair = level.Map[0]; // tile 0 followed by tile 1
        int[] expected = [0b10110011, 0b11001101, 0b00110101, 0b11010111];
        for (var shift = 0; shift < EngineFormat.Shifts; shift++)
            Assert.Equal(expected[shift], level.Pairs[shift * 8 * 256 + pair]);
    }

    [Fact]
    public void A_blank_cell_takes_the_colour_of_the_shape_entering_it()
    {
        var (blank, red) = (MakeTile(0, 7), MakeTile(0xFF, 2));
        Assert.Equal(red.Attribute, LevelCompiler.PairAttribute(blank, red));
        Assert.Equal(red.Attribute, LevelCompiler.PairAttribute(red, blank));
    }

    [Theory]
    [InlineData(0xFF, 2, 0, 0xFF, 4, 0, true)]   // red touching green
    [InlineData(0xFF, 2, 0, 0x00, 4, 0, false)]  // red then blank
    [InlineData(0xFF, 2, 0, 0xFF, 2, 0, false)]  // same colours
    [InlineData(0xFF, 2, 0, 0x00, 2, 1, true)]   // different paper always clashes
    public void Clash_rule(byte leftFill, int leftInk, int leftPaper, byte rightFill, int rightInk, int rightPaper, bool clash) =>
        Assert.Equal(clash, LevelCompiler.FindClash(
            MakeTile(leftFill, leftInk, leftPaper), MakeTile(rightFill, rightInk, rightPaper)) is not null);

    [Fact]
    public void Demo_room_is_clean_and_survives_a_save()
    {
        var project = DemoProject.Create();
        Assert.Equal(4, project.Levels.Count);
        foreach (var level in project.Levels.Select(l => LevelCompiler.Compile(project, l)))
        {
            Assert.Empty(level.Clashes);
            Assert.True(level.FitsPairBudget);
        }
        Assert.Equal(project.ToJson(), GameProject.FromJson(project.ToJson()).ToJson());
    }

    [Fact]
    public void Too_many_pairs_stops_the_build_with_an_explanation()
    {
        var project = OneLevel(256);
        for (var i = 0; i < 40; i++) project.Tiles.Add(MakeTile((byte)(i + 1), 7));
        var random = new Random(1);
        for (var r = 0; r < TileMap.Rows; r++)
            for (var c = 0; c < 256; c++) project.Levels[0].Map[c, r] = (byte)random.Next(40);
        var result = GameBuilder.Build(project, Path.Combine(Path.GetTempPath(), "unused"));
        Assert.False(result.Success);
        Assert.Contains("Too many tile pairs", result.Messages[^1]);
    }

    [Theory]
    [InlineData("""{"version":1,"name":"x","tiles":[],"map":[]}""")]
    [InlineData("""{"version":9,"name":"x","tiles":[],"map":[]}""")]
    [InlineData("""{"version":1}""")]
    public void Broken_projects_are_rejected(string json) =>
        Assert.Throws<InvalidDataException>(() => GameProject.FromJson(json));

    [Fact]
    public void Tapes_hold_blocks_with_a_flag_and_a_checksum()
    {
        TapeBlock[] blocks = [new(7, [1, 2]), new(9, [4], ThenStop: true)];
        Assert.Equal(new byte[] { 4, 0, 7, 1, 2, 4, 3, 0, 9, 4, 13 }, TapeFile.ToTap(blocks));
        byte[] expected = [.. "ZXTape!"u8, 0x1A, 1, 20, 0x32, 5, 0, 1, 0, 2, (byte)'H', (byte)'I', 0x10, 0xE8, 3, 4, 0, 7, 1, 2, 4,
            0x10, 0xE8, 3, 3, 0, 9, 4, 13, 0x2A, 0, 0, 0, 0];
        Assert.Equal(expected, TapeFile.ToTzx(blocks, "HI"));
    }

    [Fact]
    public void Title_cannot_break_the_generated_assembly() =>
        Assert.Contains("DB \"A  B  C\"", EngineFormat.ToAssembly("A\"\nB\\\u00e9C", 0));

    [Fact]
    public void Build_writes_every_format()
    {
        var folder = Directory.CreateTempSubdirectory("studio test ").FullName; // the space is deliberate
        var result = GameBuilder.Build(DemoProject.Create(), folder);
        Assert.True(result.Success, string.Join('\n', result.Messages));
        Assert.Equal(49179, new FileInfo(result.SnaPath).Length);
        Assert.Equal(131103, new FileInfo(result.Sna128Path).Length);
        Assert.True(File.Exists(result.TapPath));
        Assert.True(File.Exists(result.TzxPath));
    }
}
