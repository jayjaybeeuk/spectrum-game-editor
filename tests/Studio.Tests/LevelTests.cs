using Studio.App;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

public class LevelTests
{
    private static string Problems(GameProject project) => string.Join('|', LevelChecker.Check(project).Select(p => p.Message));

    [Fact]
    public void Demo_level_has_no_problems()
    {
        Assert.Equal("", Problems(DemoProject.Create()));
        Assert.Empty(LevelCompiler.Compile(DemoProject.Create()).Clashes);
    }

    [Fact]
    public void Layout_mistakes_are_reported()
    {
        var project = DemoProject.Create();
        project.Start = new Cell(3, 1);
        Assert.Contains("too close to the top", Problems(project));
        project.Start = new Cell(3, 12);
        Assert.Contains("inside something solid", Problems(project));

        project = DemoProject.Create();
        var first = project.Enemies[0];
        project.Enemies.Add(first);
        project.Enemies.Add(first);
        project.Enemies.Add(first);
        Assert.Contains("More than 3 enemies", Problems(project));

        project = DemoProject.Create();
        project.Map[0, 5] = (byte)project.Tiles.FindIndex(t => t.Name == "Ladder");
        Assert.Contains("first or last column", Problems(project));
        Assert.False(GameBuilder.Build(project, Path.Combine(Path.GetTempPath(), "unused")).Success);
    }

    [Fact]
    public void Levels_survive_a_save_and_version_2_files_still_open()
    {
        var project = DemoProject.Create();
        var again = GameProject.FromJson(project.ToJson());
        Assert.Equal(project.Enemies, again.Enemies);
        Assert.Equal(project.Start, again.Start);
        Assert.Equal(project.Blocks.Select(b => b.Name), again.Blocks.Select(b => b.Name));
        var old = GameProject.FromJson(project.ToJson().Replace("\"version\": 3", "\"version\": 2")
            .Replace("\"blocks\"", "\"a\"").Replace("\"start\"", "\"b\"").Replace("\"enemies\"", "\"c\""));
        Assert.Empty(old.Blocks);
        Assert.Empty(old.Enemies);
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
        var bats = session.Project.Enemies.Count(e => e.Sprite == 3);
        session.SelectSprite(2); // the skeleton
        session.DeleteSprite();
        Assert.Equal(bats, session.Project.Enemies.Count);
        Assert.All(session.Project.Enemies, e => Assert.Equal(2, e.Sprite));
        session.MoveStart(new Cell(60, 4));
        session.ResizeMap(40);
        Assert.Equal(39, session.Project.Start.Column);
        Assert.All(session.Project.Enemies, e => Assert.True(e.At.Column < 40));
        GameProject.FromJson(session.Project.ToJson());
    }
}
