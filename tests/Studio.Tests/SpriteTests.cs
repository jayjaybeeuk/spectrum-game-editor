using Studio.App;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

public class SpriteTests
{
    private static GameProject WithPlayer(Sprite? extra = null)
    {
        var project = DemoProject.Create();
        project.Sprites.RemoveAll(s => s.Role != SpriteRole.Player);
        project.Levels.RemoveRange(1, project.Levels.Count - 1);
        project.Levels[0].Enemies.Clear();
        if (extra is not null)
        {
            project.Sprites.Add(extra);
            project.Levels[0].Enemies.Add(new EnemySpawn(1, new Cell(20, 10), 2, 2)); // only placed enemies are compiled
        }
        return project;
    }

    [Fact]
    public void Outline_covers_only_pixels_touching_ink()
    {
        var frame = new SpriteFrame(16, 16) { [5, 5] = SpritePixel.Ink };
        Assert.True(frame.IsSolid(4, 4, outline: true));
        Assert.True(frame.IsSolid(5, 5, outline: false));
        Assert.False(frame.IsSolid(4, 4, outline: false));
        Assert.False(frame.IsSolid(3, 5, outline: true));
        Assert.False(new SpriteFrame(16, 16) { [5, 5] = SpritePixel.Paper }.IsSolid(4, 4, outline: true));
    }

    [Fact]
    public void Enemy_data_is_shifted_masked_cropped_and_zigzagged()
    {
        var enemy = new Sprite(16, 16) { Role = SpriteRole.Enemy, Outline = false };
        // Two lines: ink at x = 0 and 9, then ink at x = 0. Everything else is empty.
        enemy.Frames.Add(new SpriteFrame(16, 16) { [0, 3] = SpritePixel.Ink, [9, 3] = SpritePixel.Ink, [0, 4] = SpritePixel.Ink });
        var project = WithPlayer(enemy);
        var data = SpriteCompiler.CompileLevel(project, project.Levels[0], LevelCompiler.Compile(project, project.Levels[0])).Data;

        // Line 1 left to right, line 2 right to left, as (mask, pixels).
        Assert.Equal(new byte[] { 127, 128, 191, 64, 255, 0, 127, 128 }, data.From(data["enemy1_f0r0"], 8));
        // Shifted 2: x = 2 and 11, still two bytes wide.
        Assert.Equal(new byte[] { 223, 32, 239, 16, 255, 0, 223, 32 }, data.From(data["enemy1_f0r2"], 8));
        // Mirrored: x = 15 and 6.
        Assert.Equal(new byte[] { 253, 2, 254, 1, 254, 1, 255, 0 }, data.From(data["enemy1_f0l0"], 8));
        // Its address, then width 2, height 2, no columns skipped, 3 lines cropped from the top.
        var at = data["enemy1_f0r0"];
        Assert.Equal(new byte[] { (byte)at, (byte)(at >> 8), 2, 2, 0, 3, 0, 0 }, data.From(data["enemy1_frames"], 8));
    }

    [Fact]
    public void Sprites_survive_a_save_and_version_1_files_still_open()
    {
        var json = DemoProject.Create().ToJson();
        Assert.Equal(json, GameProject.FromJson(json).ToJson());
        var frame = DemoProject.Create().Sprites[0].Frames[0];
        Assert.Equal(new Box(6, 1, 11, 22), frame.Hurtbox);
        var old = GameProject.FromJson(LevelTests.Version5().Replace("\"version\": 5", "\"version\": 1").Replace("\"sprites\"", "\"ignored\"").Replace("\"enemies\"", "\"also ignored\""));
        Assert.Empty(old.Sprites);
    }

    [Theory]
    [InlineData("20x4")] // no such frame
    [InlineData("0x0")]
    [InlineData("0x255")] // the engine's end marker
    [InlineData("zero")]
    public void Bad_animation_steps_are_rejected(string step)
    {
        var json = DemoProject.Create().ToJson().Replace("\"0x8\"", $"\"{step}\"");
        Assert.Throws<InvalidDataException>(() => GameProject.FromJson(json));
    }

    [Fact]
    public void Too_many_frames_stop_the_build_with_an_explanation()
    {
        var project = DemoProject.Create();
        var enemy = project.Sprites.First(s => s.Role == SpriteRole.Enemy);
        while (enemy.Frames.Count < Sprite.MaxFrames) enemy.Frames.Add(enemy.Frames[0].Copy());
        var result = GameBuilder.Build(project, Path.Combine(Path.GetTempPath(), "unused"));
        Assert.False(result.Success);
        Assert.Contains("do not fit", result.Messages[^1]);
    }

    [Fact]
    public void Deleting_a_frame_keeps_animations_pointing_at_the_right_pictures()
    {
        var session = new EditorSession(DemoProject.Create());
        var player = session.Project.Sprites[0]; // walk is 1 2 3 2
        session.SelectSprite(0, 2);
        session.DeleteFrame();
        Assert.Equal([1, 2], player.Animations.Single(a => a.Name == "walk").Steps.Select(s => s.Frame));
        Assert.Equal([3, 4, 5], player.Animations.Single(a => a.Name == "slash").Steps.Select(s => s.Frame));
        session.Undo();
        Assert.Equal(11, session.Project.Sprites[0].Frames.Count);
    }

    [Fact]
    public void Preview_holds_each_step_for_its_duration()
    {
        var animation = new SpriteAnimation { Steps = { new AnimationStep(3, 2), new AnimationStep(5, 1) } };
        Assert.Equal(new int?[] { 3, 3, 5, 3 }, Enumerable.Range(0, 4).Select(t => AnimationPreview.FrameAt(animation, t)));
        Assert.Null(AnimationPreview.FrameAt(new SpriteAnimation(), 0));
    }
}
