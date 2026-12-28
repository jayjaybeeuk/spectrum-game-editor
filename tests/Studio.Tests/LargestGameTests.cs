using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

/// <summary>
/// The engine's code has little room to spare, and some of it grows with the project: tables of levels, tunes and enemies.
/// So the most that a project can have must still assemble.
/// </summary>
public class LargestGameTests
{
    private static GameProject Largest()
    {
        var project = DemoProject.Create();
        project.Name = new string('W', EngineFormat.MaxTitleLength);
        while (project.Levels.Count < GameProject.MaxLevels) project.Levels.Insert(0, project.Levels[0].Copy());
        foreach (var (level, i) in project.Levels.Select((l, i) => (l, i))) level.Tune = Short(i);
        project.TitleTune = Short(99);
        var crowded = project.Levels[0];
        while (crowded.Enemies.Count < EngineFormat.MaxEnemies) crowded.Enemies.Add(crowded.Enemies[0]);
        return project;

        // Too different to be taken for the same tune, and with a note for the beeper
        static Tune Short(int number)
        {
            var registers = new byte[8 * Tune.RegisterCount];
            for (var f = 0; f < 8; f++) (registers[f * 14], registers[f * 14 + 1], registers[f * 14 + 7], registers[f * 14 + 8]) = ((byte)number, 1, 0x3E, 12);
            return new Tune($"Tune {number}", registers, 0);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(64)]                     // a 48K has room to keep this picture
    [InlineData(Picture.PixelBytes)]     // but not this one
    public void The_largest_game_still_fits(int? noise)
    {
        var project = Largest();
        if (noise is { } count)
        {
            var screen = new byte[Picture.Size];
            new Random(1).NextBytes(screen.AsSpan(0, count));
            project.TitlePicture = new Picture(screen);
        }
        var folder = Directory.CreateTempSubdirectory("studio").FullName;
        var result = GameBuilder.Build(project, folder);
        Assert.True(result.Success, string.Join('\n', result.Messages));
        var symbols = File.ReadLines(Path.Combine(folder, "game.sym")).Select(l => l.Split(": EQU 0x")).Where(p => p.Length == 2)
            .ToDictionary(p => p[0], p => Convert.ToInt32(p[1], 16));
        Assert.Equal((16, 17, 32), (symbols["LEVEL_COUNT"], symbols["TUNE_COUNT"], symbols["SPAWN_COUNT"]));
        Assert.Equal((1, 1), (symbols["HAS_BOSS"], symbols["HAS_WEAPON"]));
        Assert.True(symbols["CRUMBLE_CELLS"] > 0 && symbols["PICKUP_CELLS"] > 0 && symbols["BEEPER_ROWS"] > 0);
        Assert.Equal(noise is 64 ? 1 : 0, symbols["PICTURE_KEPT"]);
    }
}
