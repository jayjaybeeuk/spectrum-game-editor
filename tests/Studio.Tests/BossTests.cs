using Avalonia.Controls;
using Studio.App;
using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

/// <summary>Bosses: a sprite in two halves and a shot, which have a level to themselves.</summary>
public class BossTests
{
    private static (GameProject Project, GameLevel Level, Sprite Boss) Arena()
    {
        var project = DemoProject.Create();
        return (project, project.Levels[^1], project.Sprites.Single(s => s.Role == SpriteRole.Boss));
    }

    private static LevelSprites Compile(GameProject project, GameLevel level) =>
        SpriteCompiler.CompileLevel(project, level, LevelCompiler.Compile(project, level));

    [Fact]
    public void A_boss_is_spawned_as_two_halves_and_a_shot()
    {
        var (project, level, boss) = Arena();
        var data = Compile(project, level).Data;
        var (i, at) = (project.Sprites.IndexOf(boss), Placement.Y(level.Enemies[0].At, 48));
        var info = EngineFormat.LevelInfoAddress;
        int Offset(string name) => EngineFormat.LevelInfo.TakeWhile(f => f.Name != name).Sum(f => f.Size);
        int Word(int address) => data.From(address, 2) is var b ? b[0] | b[1] << 8 : 0;
        Assert.Equal(3, data.From(info + Offset("SPAWNS"), 1)[0]);
        Assert.Equal(boss.Health, data.From(info + Offset("BOSS"), 1)[0]);
        Assert.Equal(data[$"enemy{i}_attack"], Word(info + Offset("BOSS_ATTACK")));
        var spawns = Enumerable.Range(0, 3).Select(n => data.From(Word(info + Offset("SPAWN_LIST")) + n * 18, 18)).ToList();
        Assert.Equal([at + 24, at], spawns.Take(2).Select(s => (int)s[2])); // the lower half thinks, so it comes first
        Assert.Equal([4, 5, 6], spawns.Select(s => (int)s[12]));
    }

    [Fact]
    public void Boxes_are_shared_between_the_halves()
    {
        var (project, level, boss) = Arena();
        boss.Frames[0].Hurtbox = new Box(4, 10, 8, 30);
        boss.Frames[0].Hitbox = new Box(2, 30, 20, 5);
        var data = Compile(project, level).Data;
        var i = project.Sprites.IndexOf(boss);
        Assert.Equal([4, 0, 8, 16, 2, 6, 20, 5], data.From(data[$"enemy{i}_boxes"], 8).Select(b => (int)b));
        Assert.Equal([4, 10, 8, 14, 0, 0, 0, 0], data.From(data[$"enemy{i}t_boxes"], 8).Select(b => (int)b));
        Assert.Equal(24 - 4 - 8, data.From(data[$"enemy{i}_boxes"] + 8, 1)[0]); // facing left
    }

    [Fact]
    public void Poses_that_look_the_same_are_stored_once()
    {
        var (project, level, boss) = Arena();
        var before = Compile(project, level).Size;
        boss.Frames.Add(boss.Frames[0].Copy());
        Assert.InRange(Compile(project, level).Size - before, 1, 2 * (8 * 8 + 16)); // only table entries and boxes
        for (var x = 0; x < 24; x++) boss.Frames[^1][x, 0] = SpritePixel.Ink;
        Assert.True(Compile(project, level).Size - before > 500);
    }

    [Fact]
    public void Mistakes_in_an_arena_are_found()
    {
        var (project, level, boss) = Arena();
        string[] Problems(bool stop) => [.. LevelChecker.Check(project, level).Where(p => p.StopsBuild == stop).Select(p => p.Message)];
        Assert.Empty(LevelChecker.Check(project, level)); // and it does not ask for an Exit
        level.Map[20, 10] = (byte)project.Tiles.FindIndex(t => t.Flags.HasFlag(TileFlags.Exit));
        Assert.Contains(Problems(false), p => p.Contains("without a fight"));
        level.Enemies.Add(new EnemySpawn(2, new Cell(20, 10), 1, 1));
        Assert.Contains(Problems(true), p => p.Contains("to itself"));
        level.Enemies.RemoveAt(1);
        project.Sprites.RemoveAll(s => s.Role == SpriteRole.Shot);
        Assert.Contains(Problems(true), p => p.Contains("Shot sprite"));
        Assert.False(GameBuilder.Build(project, Directory.CreateTempSubdirectory("studio").FullName).Success);
        project.Sprites[0].Frames[8].Hurtbox = new Box(5, 4, 12, 20);
        Assert.Contains(Problems(false), p => p.Contains("Crouching"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_a_crouch_the_first_frame_has_to_duck(bool emptied)
    {
        var (project, level, _) = Arena();
        var player = project.Sprites[0];
        var crouch = player.Animations.Single(a => a.Name == SpriteAnimation.Crouch);
        if (emptied) crouch.Steps.Clear(); else player.Animations.Remove(crouch);
        Assert.Contains(LevelChecker.Check(project, level), p => p.Message.Contains("Crouching"));
        player.Frames[0].Hurtbox = new Box(5, 10, 12, 14);
        Assert.DoesNotContain(LevelChecker.Check(project, level), p => p.Message.Contains("Crouching"));
    }

    [Fact]
    public void Without_a_player_there_is_no_boss_either()
    {
        var (project, level, _) = Arena();
        project.Sprites.RemoveAll(s => s.Role == SpriteRole.Player);
        foreach (var l in project.Levels)
            for (var i = 0; i < l.Enemies.Count; i++) l.Enemies[i] = l.Enemies[i] with { Sprite = l.Enemies[i].Sprite - 1 };
        Assert.NotNull(SpriteCompiler.BossOf(project, level));
        var data = Compile(project, level).Data;
        var boss = EngineFormat.LevelInfoAddress + EngineFormat.LevelInfo.TakeWhile(f => f.Name != "BOSS").Sum(f => f.Size);
        Assert.Equal(0, data.From(boss, 1)[0]);
        Assert.DoesNotContain(data.Labels.Keys, l => l.StartsWith("enemy"));
    }

    [Theory]
    [InlineData("\"role\": \"Boss\"", "\"role\": \"Enemy\"")]
    [InlineData("\"role\": \"Shot\"", "\"role\": \"Boss\"")]
    [InlineData("\"role\": \"Shot\"", "\"role\": \"Wizard\"")]
    [InlineData("\"health\": 12", "\"health\": 17")]
    public void Bad_bosses_are_rejected(string good, string bad)
    {
        var json = DemoProject.Create().ToJson();
        Assert.Contains(good, json);
        Assert.Throws<InvalidDataException>(() => GameProject.FromJson(json.Replace(good, bad)));
    }

    [Fact]
    public Task A_boss_is_added_and_placed_in_the_editor() => EditorTests.OnWindow(window =>
    {
        var session = window.Session;
        var before = session.Project.ToJson();
        session.AddSprite(SpriteRole.Boss, 24, Sprite.BossHeight);
        session.AddLevel(copySelected: false);
        session.SelectEnemySprite(session.SelectedSprite);
        Assert.True(session.AddEnemy(new Cell(30, 10)));
        Assert.Equal(12, session.Enemy!.Left);
        var view = EditorTests.OpenSprites(window);
        T Control<T>(string name) where T : Control => view.FindControl<T>(name)!;
        Assert.Equal(["walk", "attack"], Control<ComboBox>("AnimationBox").ItemsSource!.Cast<string>());
        Assert.False(Control<StackPanel>("BehaviourPanel").IsVisible);
        Control<NumericUpDown>("Health").Value = Sprite.MaxBossHealth;
        Assert.Equal(16, session.Sprite!.Health);
        session.SelectSprite(session.Project.Sprites.FindIndex(s => s.Role == SpriteRole.Shot));
        Assert.False(Control<StackPanel>("HealthPanel").IsVisible);
        session.SelectSprite(session.Project.Sprites.FindIndex(s => s.Name == "Horned king"), 3);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        EditorTests.Screenshot(window, "boss.png");
        while (session.CanUndo) session.Undo();
        Assert.Equal(before, session.Project.ToJson());
        return Task.CompletedTask;
    });
}
