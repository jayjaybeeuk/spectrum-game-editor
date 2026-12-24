using Studio.App;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

public class LevelTests
{
    private static string Problems(GameProject project) => string.Join('|', project.Levels.SelectMany(l => LevelChecker.Check(project, l)).Select(p => p.Message));

    /// <summary>A project saved before there could be several levels.</summary>
    internal static string Version5() => File.ReadAllText(Path.Combine(SoundTests.Root(), "tests", "data", "physics-maze.json"));

    [Fact]
    public void Demo_level_has_no_problems()
    {
        Assert.Equal("", Problems(DemoProject.Create()));
    }

    [Fact]
    public void Layout_mistakes_are_reported()
    {
        var project = DemoProject.Create();
        project.Levels[0].Start = new Cell(3, 1);
        Assert.Contains("too close to the top", Problems(project));
        project.Levels[0].Start = new Cell(3, 12);
        Assert.Contains("inside something solid", Problems(project));

        project = DemoProject.Create();
        var first = project.Levels[0].Enemies[0];
        project.Levels[0].Enemies.Add(first);
        project.Levels[0].Enemies.Add(first);
        project.Levels[0].Enemies.Add(first);
        Assert.Contains("More than 3 enemies", Problems(project));

        project = DemoProject.Create();
        project.Levels[0].Map[0, 5] = (byte)project.Tiles.FindIndex(t => t.Name == "Ladder");
        Assert.Contains("first or last column", Problems(project));
        Assert.False(GameBuilder.Build(project, Path.Combine(Path.GetTempPath(), "unused")).Success);
    }

    [Fact]
    public void Levels_survive_a_save_and_version_2_files_still_open()
    {
        var project = DemoProject.Create();
        var again = GameProject.FromJson(project.ToJson());
        Assert.Equal(project.Levels[0].Enemies, again.Levels[0].Enemies);
        Assert.Equal(project.Levels[0].Start, again.Levels[0].Start);
        Assert.Equal(project.Blocks.Select(b => b.Name), again.Blocks.Select(b => b.Name));
        project = GameProject.FromJson(Version5());
        Assert.NotEmpty(project.Levels[0].Enemies);
        var old = GameProject.FromJson(Version5().Replace("\"version\": 5", "\"version\": 2")
            .Replace("\"blocks\"", "\"a\"").Replace("\"start\"", "\"b\"").Replace("\"enemies\"", "\"c\""));
        Assert.Empty(old.Blocks);
        Assert.Empty(old.Levels[0].Enemies);
        // Version 3 had no pickups or fighting, so its enemies get the defaults.
        var three = GameProject.FromJson(Version5().Replace("\"version\": 5", "\"version\": 3").Replace("\"pickup\"", "\"a\"").Replace("\"enemy\"", "\"b\""));
        Assert.Equal(project.Levels[0].Enemies, three.Levels[0].Enemies);
        Assert.All(three.Tiles, t => Assert.Equal(Pickup.None, t.Pickup));
        Assert.All(three.Sprites, s => Assert.Equal((Behaviour.Patrol, 1, 1, 100), (s.Behaviour, s.Health, s.Damage, s.Points)));
    }

    [Fact]
    public void Fighting_settings_survive_a_save()
    {
        var project = DemoProject.Create();
        var again = GameProject.FromJson(project.ToJson());
        Assert.Contains(project.Tiles, t => t.Pickup == Pickup.Weapon);
        Assert.Equal(project.Tiles.Select(t => (t.Pickup, t.Flags)), again.Tiles.Select(t => (t.Pickup, t.Flags)));
        Assert.Contains(project.Sprites, s => s.Behaviour == Behaviour.Swing);
        Assert.Equal(project.Sprites.Select(s => (s.Behaviour, s.Health, s.Damage, s.Points)),
            again.Sprites.Select(s => (s.Behaviour, s.Health, s.Damage, s.Points)));
    }

    [Theory]
    [InlineData("\"pickup\": \"Potion\"", "\"pickup\": \"Poison\"")]
    [InlineData("\"behaviour\": \"Fly\"", "\"behaviour\": \"7\"")]
    [InlineData("\"health\": 2", "\"health\": 0")]
    [InlineData("\"damage\": 2", "\"damage\": 9")]
    [InlineData("\"points\": 150", "\"points\": 155")]
    public void Bad_fighting_settings_are_rejected(string good, string bad) => Bad_enemies_are_rejected(good, bad);

    [Fact]
    public void Tiles_that_vanish_are_checked()
    {
        var project = DemoProject.Create();
        byte Tile(string name) => (byte)project.Tiles.FindIndex(t => t.Name == name);
        project.Levels[0].Map[project.Levels[0].Map.Columns - 1, 2] = Tile("Gem");
        Assert.Contains("last column", Problems(project));

        project = DemoProject.Create();
        project.Levels[0].Map[20, 2] = Tile("Gem");
        project.Levels[0].Map[21, 2] = Tile("Crumbling");
        Assert.Contains("need a gap", Problems(project));

        project = DemoProject.Create();
        for (var c = 10; c < 80; c++) project.Levels[0].Map[c, 1] = Tile("Gem");
        Assert.Contains("The most is 64", Problems(project));

        project = DemoProject.Create();
        foreach (var tile in project.Tiles.Where(LevelCompiler.IsEmpty)) tile.Flags = TileFlags.Platform;
        Assert.Contains("empty tile", Problems(project));
    }

    [Fact]
    public void Taking_a_tile_changes_both_pairs_it_belongs_to()
    {
        var project = DemoProject.Create();
        var level = LevelCompiler.Compile(project, project.Levels[0]);
        var gem = project.Tiles.FindIndex(t => t.Name == "Gem");
        var at = (from r in Enumerable.Range(0, TileMap.Rows) from c in Enumerable.Range(1, project.Levels[0].Map.Columns - 2)
                  where project.Levels[0].Map[c, r] == gem select (c, r)).First();
        var (own, before) = (level.Map[at.r * 256 + at.c], level.Map[at.r * 256 + at.c - 1]);
        Assert.Contains(level.LeftRemoved, p => p.From == own && p.Pickup == Pickup.Treasure);
        Assert.Contains(level.RightRemoved, p => p.From == before);
    }

    [Theory]
    [InlineData("\"sprite\": 2", "\"sprite\": 0")]     // the player
    [InlineData("\"sprite\": 2", "\"sprite\": 99")]
    [InlineData("\"left\": 3", "\"left\": -1")]
    [InlineData("\"row\": 10", "\"row\": 14")]
    public void Bad_enemies_are_rejected(string good, string bad)
    {
        var json = DemoProject.Create().ToJson();
        Assert.Contains(good, json);
        Assert.Throws<InvalidDataException>(() => GameProject.FromJson(json.Replace(good, bad)));
    }

    [Fact]
    public void Deleting_a_sprite_or_narrowing_the_map_keeps_the_level_valid()
    {
        var session = new EditorSession(DemoProject.Create());
        var rest = session.Level.Enemies.Where(e => e.Sprite != 2).Select(e => e.Sprite - 1).ToList();
        session.SelectSprite(2); // the skeleton
        session.DeleteSprite();
        Assert.Equal(rest, session.Level.Enemies.Select(e => e.Sprite));
        session.MoveStart(new Cell(60, 4));
        session.ResizeMap(40);
        Assert.Equal(39, session.Level.Start.Column);
        Assert.All(session.Level.Enemies, e => Assert.True(e.At.Column < 40));
        GameProject.FromJson(session.Project.ToJson());
    }
}
