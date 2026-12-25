using Studio.App;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

/// <summary>What the editor works out again after each change, and whether there is anything to save.</summary>
public class SessionTests
{
    [Fact]
    public void Undoing_back_to_the_saved_project_leaves_nothing_to_save()
    {
        var session = new EditorSession(DemoProject.Create());
        Assert.False(session.IsDirty);
        session.Edit(() => session.Tile.Name = "One");
        Assert.True(session.IsDirty);
        session.Undo();
        Assert.False(session.IsDirty);
        session.Redo();
        Assert.True(session.IsDirty);

        session.Save(Path.Combine(Directory.CreateTempSubdirectory("studio").FullName, "game.json"));
        Assert.False(session.IsDirty);
        session.Undo(); // now it is the undone project that differs from the file
        Assert.True(session.IsDirty);
        session.Redo();
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Looking_around_and_clicking_without_a_change_leave_nothing_to_save()
    {
        var session = new EditorSession(DemoProject.Create());
        session.SelectLevel(2);
        session.Select(3);
        session.BeginEdit();
        Assert.False(session.IsDirty);

        // A stroke that puts everything back has to be undone before that is noticed.
        session.BeginEdit();
        session.Tile[0, 0] ^= true;
        session.Touch(Parts.Tiles);
        session.Tile[0, 0] ^= true;
        session.Touch(Parts.Tiles);
        session.Undo();
        Assert.False(session.IsDirty);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void Only_what_a_change_affects_is_worked_out_again()
    {
        var session = new EditorSession(DemoProject.Create());
        var (compiled, problems, map) = (session.Compiled, session.Problems, session.Version(Parts.Tiles | Parts.Map));
        session.SetEffectLength(5);
        Assert.Same(compiled, session.Compiled);
        Assert.Same(problems, session.Problems);
        session.EditSprites(() => session.Frame![0, 0] = SpritePixel.Ink);
        session.MoveStart(new Cell(5, 10));
        Assert.Same(compiled, session.Compiled);
        Assert.Equal(map, session.Version(Parts.Tiles | Parts.Map));
        var sound = session.Version(Parts.Sound);
        session.Edit(() => session.Level.Map[9, 1] = 3, Parts.Map);
        Assert.NotSame(compiled, session.Compiled);
        Assert.Equal(sound, session.Version(Parts.Sound));
        (compiled, problems) = (session.Compiled, session.Problems);
        session.Edit(() => session.Project.TitlePicture = new Picture(new byte[Picture.Size]), Parts.Picture);
        Assert.Same(compiled, session.Compiled);
        Assert.Same(problems, session.Problems);
        Assert.Equal(sound, session.Version(Parts.Sound));
    }

    /// <summary>After every kind of edit, the shortcuts have to give what starting again from the project does.</summary>
    [Fact]
    public void Shortcuts_give_the_same_answers_as_starting_again()
    {
        var session = new EditorSession(DemoProject.Create());
        byte Tile(string name) => (byte)session.Project.Tiles.FindIndex(t => t.Name == name);
        void Check(string after)
        {
            var fresh = new EditorSession(GameProject.FromJson(session.Project.ToJson()));
            fresh.SelectLevel(session.SelectedLevel);
            Assert.True(fresh.SpriteBytes == session.SpriteBytes, $"{after}: {session.SpriteBytes} bytes, not {fresh.SpriteBytes}");
            Assert.True(fresh.Problems.SequenceEqual(session.Problems), $"{after}: {string.Join('|', session.Problems)}");
            Assert.True(fresh.Compiled.Map.SequenceEqual(session.Compiled.Map) && fresh.Compiled.Tiles.SequenceEqual(session.Compiled.Tiles), after);
        }
        Check("nothing");
        session.Edit(() => session.Level.Map[20, 2] = Tile("Gem"), Parts.Map);
        Check("placing a gem");
        session.Edit(() => session.Level.Map[21, 2] = Tile("Crumbling"), Parts.Map);
        Check("placing a mistake beside it");
        Assert.Contains(session.Problems, p => p.StopsBuild);
        session.SelectLevel(1);
        Check("opening another level");
        Assert.Contains(session.Problems, p => p.Message.StartsWith("Level 1: "));
        session.SelectTool(MapTool.Enemies);
        session.AddEnemy(new Cell(40, 10));
        Check("adding an enemy");
        session.DeleteEnemy();
        Check("deleting it");
        session.Select(Tile("Gem"));
        session.SetPickup(Pickup.None);
        Check("a tile that is no longer a pickup");
        session.SelectSprite(2);
        session.AddFrame(copySelected: true);
        Check("adding a frame");
        session.EditSprites(() => session.Frame![3, 3] = SpritePixel.Paper);
        Check("drawing on it");
        session.ShiftFrame(1, 0);
        Check("shifting it");
        session.FlipFrame(upsideDown: true);
        Check("flipping it");
        session.DuplicateSprite();
        Check("duplicating the sprite");
        session.DeleteSprite();
        Check("deleting a sprite");
        session.MoveLevel(1);
        Check("moving a level");
        session.DeleteLevel();
        Check("deleting a level");
        while (session.CanUndo)
        {
            session.Undo();
            Check("undoing");
        }
    }

    [Fact]
    public void Deleting_a_sprite_keeps_the_kind_of_enemy_being_placed()
    {
        var session = new EditorSession(DemoProject.Create());
        var last = session.Project.Sprites.FindLastIndex(s => s.Role == SpriteRole.Enemy);
        var chosen = session.Project.Sprites[last];
        session.SelectEnemySprite(last);
        session.SelectSprite(session.Project.Sprites.FindIndex(s => s.Role == SpriteRole.Enemy));
        session.DeleteSprite();
        Assert.Same(chosen, session.Project.Sprites[session.EnemySprite]);
    }

    [Fact]
    public void A_tile_is_a_pickup_or_crumbles_but_not_both()
    {
        var project = DemoProject.Create();
        var gem = project.Tiles.Single(t => t.Name == "Gem");
        gem.Flags |= TileFlags.Crumble;
        var problem = Assert.Single(LevelChecker.Check(project, project.Levels.First(l => LevelChecker.Check(project, l).Count > 0)), p => p.Message.Contains("'Gem' is both"));
        Assert.True(problem.StopsBuild);

        var session = new EditorSession(DemoProject.Create());
        session.Select(session.Project.Tiles.FindIndex(t => t.Name == "Gem"));
        session.SetFlag(TileFlags.Solid, true);
        Assert.Equal(Pickup.Treasure, session.Tile.Pickup);
        session.SetFlag(TileFlags.Crumble, true);
        Assert.Equal((Pickup.None, TileFlags.Solid | TileFlags.Crumble), (session.Tile.Pickup, session.Tile.Flags));
        session.SetPickup(Pickup.Potion);
        Assert.Equal((Pickup.Potion, TileFlags.Solid), (session.Tile.Pickup, session.Tile.Flags));
        session.Undo();
        Assert.Equal((Pickup.None, TileFlags.Solid | TileFlags.Crumble), (session.Tile.Pickup, session.Tile.Flags));
    }

    [Fact]
    public void Stopping_a_sound_never_throws()
    {
        // A folder in the way cannot be deleted as a file, much like one another program is using.
        var player = new SystemSoundPlayer(Directory.CreateTempSubdirectory("studio").FullName);
        player.Stop();
        player.Stop();
    }
}
