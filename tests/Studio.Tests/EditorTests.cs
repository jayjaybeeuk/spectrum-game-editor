using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Studio.App;
using Studio.Core.Model;

namespace Studio.Tests;

/// <summary>Drives the real window with simulated mouse input.</summary>
public class EditorTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont(); // as the app does, so text is the same size on every system

    private static readonly HeadlessUnitTestSession Ui = HeadlessUnitTestSession.StartNew(typeof(EditorTests));

    internal static Task OnWindow(Func<MainWindow, Task> test, string? path = null) => Ui.Dispatch(async () =>
    {
        var window = new MainWindow(path);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await test(window);
        return 0;
    }, CancellationToken.None);

    private static Point At(MainWindow window, string name, double x, double y) =>
        window.FindControl<Control>(name)!.TranslatePoint(new Point(x, y), window)!.Value;

    [Fact]
    public Task Painting_the_map_is_one_undo_step() => OnWindow(window =>
    {
        var before = window.Session.Project.ToJson();
        window.Session.Select(1);
        window.MouseDown(At(window, "Map", 12, 60), MouseButton.Left);
        window.MouseMove(At(window, "Map", 36, 60));
        window.MouseMove(At(window, "Map", 60, 60));
        window.MouseUp(At(window, "Map", 60, 60), MouseButton.Left);
        for (var c = 0; c < 3; c++) Assert.Equal(1, window.Session.Level.Map[c, 2]);
        Assert.True(window.Session.IsDirty);
        window.Session.Undo();
        Assert.Equal(before, window.Session.Project.ToJson());
        Assert.False(window.Session.IsDirty);
        window.Session.Redo();
        Assert.Equal(1, window.Session.Level.Map[1, 2]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Tile_editor_draws_ink_and_paper() => OnWindow(window =>
    {
        window.MouseDown(At(window, "TileEditor", 16, 16), MouseButton.Left);
        window.MouseUp(At(window, "TileEditor", 16, 16), MouseButton.Left);
        Assert.True(window.Session.Tile[0, 0]);
        window.MouseDown(At(window, "TileEditor", 16, 16), MouseButton.Right);
        window.MouseUp(At(window, "TileEditor", 16, 16), MouseButton.Right);
        Assert.False(window.Session.Tile[0, 0]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Clashes_are_reported_while_painting() => OnWindow(window =>
    {
        window.Session.Select(2); // red brick beside a cyan pillar at column 6
        window.MouseDown(At(window, "Map", 5 * 24 + 12, 7 * 24 + 12), MouseButton.Left);
        window.MouseUp(At(window, "Map", 5 * 24 + 12, 7 * 24 + 12), MouseButton.Left);
        Assert.Contains("1 colour clash", window.FindControl<TextBlock>("ClashText")!.Text);
        Screenshot(window, "editor-clash.png");
        return Task.CompletedTask;
    });

    [Fact]
    public Task Build_button_makes_a_tape_beside_the_project()
    {
        var folder = Directory.CreateTempSubdirectory("studio").FullName;
        var path = Path.Combine(folder, "game.json");
        DemoProject.Create().Save(path);
        return OnWindow(async window =>
        {
            var result = await window.Build();
            Assert.True(result!.Success, string.Join('\n', result.Messages));
            Assert.True(File.Exists(Path.Combine(folder, "build", "game.tap")));
            Screenshot(window, "editor.png");
        }, path);
    }

    /// <summary>Drags across map cells, scrolling the map so they are in view.</summary>
    private static void OnMap(MainWindow window, int fromColumn, int fromRow, int toColumn, int toRow, MouseButton button = MouseButton.Left)
    {
        var map = window.FindControl<MapCanvas>("Map")!;
        var scroll = (ScrollViewer)map.Parent!;
        scroll.Offset = new Vector(Math.Max(0, (Math.Min(fromColumn, toColumn) - 2) * 24), 0);
        Dispatcher.UIThread.RunJobs();
        Point Middle(int c, int r) => map.TranslatePoint(new Point(c * 24 + 12, r * 24 + 12), window)!.Value;
        window.MouseDown(Middle(fromColumn, fromRow), button);
        for (var (c, r) = (fromColumn, fromRow); (c, r) != (toColumn, toRow);)
        {
            c += Math.Sign(toColumn - c);
            r += Math.Sign(toRow - r);
            window.MouseMove(Middle(c, r));
        }
        window.MouseUp(Middle(toColumn, toRow), button);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Choose(MainWindow window, string radio)
    {
        window.FindControl<RadioButton>(radio)!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
    }

    private static int TileNamed(MainWindow window, string name) => window.Session.Project.Tiles.FindIndex(t => t.Name == name);
    private static int BlockNamed(MainWindow window, string name) => window.Session.Project.Blocks.FindIndex(b => b.Name == name);

    /// <summary>
    /// Builds a level from an empty map with the mouse alone. tools/verify.sh sets STUDIO_LEVEL, then finds a
    /// route through the saved level and plays it on the simulated Spectrum.
    /// </summary>
    [Fact]
    public Task A_whole_level_can_be_made_with_the_mouse() => OnWindow(window =>
    {
        window.Use(new EditorSession(DemoProject.CreateEmpty()));
        var session = window.Session;
        Assert.Contains(session.Problems, p => p.Message.Contains("no ground"));
        Assert.Contains(session.Problems, p => p.Message.Contains("no Exit"));

        session.SelectBlock(BlockNamed(window, "Ground"));
        Dispatcher.UIThread.RunJobs();
        OnMap(window, 0, 12, 19, 12);
        OnMap(window, 24, 12, 63, 12);                     // leaves a gap to jump
        Choose(window, "TilesTool");
        session.Select(TileNamed(window, "Platform"));
        OnMap(window, 33, 4, 44, 4);                      // one blank cell from the ladder, or the colours clash
        session.Select(TileNamed(window, "Ladder"));
        OnMap(window, 31, 4, 31, 11);
        // The only way out is over the platform: the wall is too tall to jump.
        session.Select(TileNamed(window, "Dark rock"));
        OnMap(window, 42, 5, 42, 11);
        session.Select(TileNamed(window, "Fire"));
        OnMap(window, 39, 11, 39, 11);
        session.SelectBlock(BlockNamed(window, "Gate top"));
        OnMap(window, 58, 8, 58, 8);
        session.SelectBlock(BlockNamed(window, "Gate"));
        OnMap(window, 58, 10, 58, 10);
        Choose(window, "EnemiesTool");
        OnMap(window, 50, 11, 52, 11);                     // placed, then dragged
        Choose(window, "StartTool");
        OnMap(window, 5, 11, 5, 11);

        Assert.Equal(new Cell(52, 11), Assert.Single(session.Level.Enemies).At);
        Assert.Equal(new Cell(5, 11), session.Level.Start);
        Assert.Empty(session.Problems);
        Assert.Empty(session.Compiled.Clashes);
        Screenshot(window, "level-made.png");
        if (Environment.GetEnvironmentVariable("STUDIO_LEVEL") is { Length: > 0 } path) session.Project.Save(path);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Enemies_are_selected_moved_and_deleted() => OnWindow(window =>
    {
        var session = window.Session;
        var before = session.Project.ToJson();
        var count = session.Level.Enemies.Count;
        var first = session.Level.Enemies[0];
        Choose(window, "EnemiesTool");
        OnMap(window, first.At.Column, first.At.Row, first.At.Column, first.At.Row);
        Screenshot(window, "enemies.png");
        window.FindControl<NumericUpDown>("PatrolLeft")!.Value = 1;
        Assert.Equal(first with { Left = 1 }, session.Level.Enemies[0]);
        OnMap(window, first.At.Column, first.At.Row, first.At.Column, first.At.Row, MouseButton.Right);
        Assert.Equal(count - 1, session.Level.Enemies.Count);
        session.Undo();
        session.Undo();
        Assert.Equal(before, session.Project.ToJson());
        return Task.CompletedTask;
    });

    [Fact]
    public Task Levels_are_chosen_named_and_tested_from_the_window()
    {
        var folder = Directory.CreateTempSubdirectory("studio").FullName;
        var path = Path.Combine(folder, "game.json");
        DemoProject.Create().Save(path);
        return OnWindow(async window =>
        {
            void Press(string name)
            {
                var button = window.FindControl<Button>(name)!;
                Assert.True(button.IsEnabled && button.IsVisible, name);
                var at = At(window, name, button.Bounds.Width / 2, button.Bounds.Height / 2);
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            var (session, box) = (window.Session, window.FindControl<ComboBox>("LevelBox")!);
            Assert.Equal(4, box.Items.Count);
            Assert.False(window.FindControl<Button>("EarlierButton")!.IsEnabled);
            box.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("THE CASTLE", session.Level.Name);
            Assert.Equal(144, (int)window.FindControl<NumericUpDown>("MapWidth")!.Value!);
            Screenshot(window, "levels.png");
            Assert.False(session.IsDirty);              // looking is not a change
            Press("CopyLevelButton");
            window.FindControl<TextBox>("LevelName")!.Text = "THE KEEP";
            Press("EarlierButton");
            Assert.Equal(["THE OLD ROAD", "THE DEEP CAVES", "THE KEEP", "THE CASTLE", "THE HORNED KING"], session.Project.Levels.Select(l => l.Name));
            Assert.Equal("3. THE KEEP", box.SelectedItem);
            Press("DeleteLevelButton");
            Assert.Equal(4, session.Project.Levels.Count);

            window.FindControl<TabControl>("Tabs")!.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            var sound = window.FindControl<SoundView>("Sound")!;
            sound.FindControl<ComboBox>("LevelBox")!.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            var tunes = sound.FindControl<ComboBox>("LevelTuneBox")!;
            Assert.Equal("Under the Hill", tunes.SelectedItem);
            Screenshot(window, "level-music.png");
            tunes.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Assert.Null(session.Level.Tune);
            tunes.SelectedItem = "The Broken Road";     // the title's tune can be used again
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("The Broken Road", session.Level.Tune!.Name);

            var result = await window.Build(testLevel: true);
            Assert.True(result!.Success, string.Join('\n', result.Messages));
            Assert.Contains(result.Messages, m => m.Contains("starts at level 2"));
            Assert.True(File.Exists(Path.Combine(folder, "build", "test", "game.tap")));
        }, path);
    }

    [Fact]
    public Task Blocks_are_built_from_tiles_and_stamped() => OnWindow(window =>
    {
        var session = window.Session;
        session.Select(1);
        session.AddBlock();
        session.Select(3);
        Dispatcher.UIThread.RunJobs();
        Drag(window, window.FindControl<BlockCanvas>("BlockEditor")!, new Point(70, 20), new Point(70, 20));
        Assert.Equal(new byte[] { 1, 3, 1, 1 }, session.Block!.Tiles);
        OnMap(window, 11, 3, 11, 3);                        // an odd cell still fills its 16x16 square
        Assert.Equal((1, 3, 1, 1), ((int)session.Level.Map[10, 2], (int)session.Level.Map[11, 2],
            (int)session.Level.Map[10, 3], (int)session.Level.Map[11, 3]));
        window.FindControl<CheckBox>("BehaviourBox")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "blocks.png");
        while (session.Block is not null) session.DeleteBlock();
        return Task.CompletedTask;
    });

    internal static SpriteView OpenSprites(MainWindow window)
    {
        window.FindControl<TabControl>("Tabs")!.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        return window.FindControl<SpriteView>("Sprites")!;
    }

    private static void Drag(MainWindow window, Control on, Point from, Point to, MouseButton button = MouseButton.Left)
    {
        window.MouseDown(on.TranslatePoint(from, window)!.Value, button);
        window.MouseMove(on.TranslatePoint(to, window)!.Value, button == MouseButton.Left ? RawInputModifiers.LeftMouseButton : RawInputModifiers.RightMouseButton);
        window.MouseUp(on.TranslatePoint(to, window)!.Value, button);
    }

    [Fact]
    public Task Letting_go_outside_the_effect_ends_the_drag() => OnWindow(window =>
    {
        window.FindControl<TabControl>("Tabs")!.SelectedIndex = 2;
        window.Session.SelectEffect(SoundEvent.BeatEnemy);
        Dispatcher.UIThread.RunJobs();
        var shape = window.FindControl<SoundView>("Sound")!.FindControl<EffectCanvas>("Shape")!;
        Point At(double x, double y) => shape.TranslatePoint(new Point(x, y), window)!.Value;
        var volume = EffectCanvas.Gap * 2 + EffectCanvas.PitchHeight;
        window.MouseDown(At(5, volume + 2), MouseButton.Left);
        Assert.Equal(SoundStep.MaxVolume, window.Session.Effect[0].Volume);
        window.MouseMove(At(5, -40), RawInputModifiers.LeftMouseButton);
        window.MouseUp(At(5, -40), MouseButton.Left);
        var after = window.Session.Effect.ToList();
        window.MouseMove(At(5, volume + EffectCanvas.VolumeHeight - 2));
        window.MouseMove(At(65, volume + EffectCanvas.VolumeHeight - 2));
        Assert.Equal(after, window.Session.Effect);

        // The same when nobody says the button was let go, as when another window takes over.
        window.MouseDown(At(5, volume + 2), MouseButton.Left);
        window.MouseMove(At(65, volume + EffectCanvas.VolumeHeight - 2));
        Assert.Equal(after, window.Session.Effect);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Only_a_weapon_has_a_place_to_be_held() => OnWindow(window =>
    {
        var view = OpenSprites(window);
        foreach (var (sprite, i) in window.Session.Project.Sprites.Select((s, i) => (s, i)).ToList())
        {
            window.Session.SelectSprite(i);
            foreach (var panel in new[] { "OffsetXPanel", "OffsetYPanel" })
                Assert.Equal(sprite.Role == SpriteRole.Weapon, view.FindControl<StackPanel>(panel)!.IsVisible);
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Choosing_a_pickup_stops_a_tile_crumbling() => OnWindow(window =>
    {
        window.Session.Select(window.Session.Project.Tiles.FindIndex(t => t.Name == "Gem"));
        CheckBox Crumble() => window.FindControl<Panel>("FlagBoxes")!.Children.OfType<CheckBox>().Single(b => b.Content is TextBlock { Text: "Crumble" });
        var pickup = window.FindControl<ComboBox>("PickupBox")!;
        Crumble().IsChecked = true;
        Assert.Equal(Pickup.None, pickup.SelectedItem);
        pickup.SelectedItem = Pickup.Potion;
        Assert.False(Crumble().IsChecked);
        Assert.Equal((Pickup.Potion, TileFlags.None), (window.Session.Tile.Pickup, window.Session.Tile.Flags));
        return Task.CompletedTask;
    });

    [Fact]
    public Task An_emulator_that_cannot_be_remembered_is_still_used() => OnWindow(window =>
    {
        var (before, folder) = (Emulator.SettingsFile, Directory.CreateTempSubdirectory("studio").FullName);
        try
        {
            var program = Path.Combine(folder, "emulator");
            File.WriteAllText(program, "");
            Emulator.SettingsFile = Path.Combine(program, "settings.json"); // a file where its folder should be
            window.UseEmulator(program);
            Assert.Contains("could not be saved", window.FindControl<TextBox>("Log")!.Text);
            Assert.True(Emulator.IsConfigured);
            Emulator.SettingsFile = Path.Combine(folder, "new", "settings.json");
            window.UseEmulator(folder);
            Assert.Contains("new", Directory.GetDirectories(folder).Select(Path.GetFileName));
            Assert.Equal(OperatingSystem.IsMacOS(), Emulator.IsConfigured); // only there is a folder an application
            Emulator.Path = null;
            Assert.Null(Emulator.Path);
        }
        finally { Emulator.SettingsFile = before; }
        return Task.CompletedTask;
    });

    [Fact]
    public void A_Mac_emulator_is_found_from_its_folder_or_one_inside_it()
    {
        var app = Path.Combine(Path.GetTempPath(), "Applications", "My Emulator.app");
        Assert.Equal(app, Emulator.MacAppAt(app));
        Assert.Equal(app, Emulator.MacAppAt(app + Path.DirectorySeparatorChar));
        Assert.Equal(app, Emulator.MacAppAt(Path.Combine(app, "Contents", "MacOS")));
        Assert.Null(Emulator.MacAppAt(Path.GetDirectoryName(app)!));
    }

    [Fact]
    public Task Sprite_pixels_and_boxes_are_drawn_with_the_mouse() => OnWindow(window =>
    {
        var view = OpenSprites(window);
        var canvas = view.FindControl<SpriteCanvas>("FrameEditor")!;
        Drag(window, canvas, new Point(8, 8), new Point(24, 8));
        var frame = window.Session.Frame!;
        Assert.Equal(SpritePixel.Ink, frame[0, 0]);
        Assert.Equal(SpritePixel.Ink, frame[1, 0]);
        Drag(window, canvas, new Point(8, 8), new Point(8, 8), MouseButton.Right);
        Assert.Equal(SpritePixel.Clear, frame[0, 0]);
        view.FindControl<RadioButton>("AttackTool")!.IsChecked = true;
        Drag(window, canvas, new Point(100, 100), new Point(20, 40)); // dragged backwards
        Assert.Equal(new Box(1, 2, 6, 5), frame.Hitbox);
        window.Session.Undo();
        Assert.Null(window.Session.Frame!.Hitbox);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Buttons_flip_and_move_a_frame_and_duplicate_a_sprite() => OnWindow(window =>
    {
        var view = OpenSprites(window);
        var session = window.Session;
        var before = session.Project.ToJson();
        void Click(string name)
        {
            var button = view.FindControl<Button>(name)!;
            Drag(window, button, new Point(8, 8), new Point(8, 8));
            Dispatcher.UIThread.RunJobs();
        }
        Click("CopySprite");
        Assert.Equal(session.Project.Sprites.Count - 1, view.FindControl<ListBox>("SpriteList")!.SelectedIndex);
        Screenshot(window, "duplicate.png");
        foreach (var (name, expected) in new (string, Func<SpriteFrame, SpriteFrame>)[]
                 {
                     ("FlipAcross", f => f.Flipped(false)), ("FlipOver", f => f.Flipped(true)),
                     ("ShiftLeft", f => f.Shifted(-1, 0)), ("ShiftRight", f => f.Shifted(1, 0)),
                     ("ShiftUp", f => f.Shifted(0, -1)), ("ShiftDown", f => f.Shifted(0, 1)),
                 })
        {
            var frame = session.Frame!;
            Click(name);
            Assert.False(session.Frame!.SameAs(frame), name);
            Assert.True(session.Frame.SameAs(expected(frame)), name);
        }
        for (var i = 0; i < 7; i++) session.Undo(); // one step each
        Assert.Equal(before, session.Project.ToJson());
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_sprite_tab_follows_the_project() => OnWindow(window =>
    {
        var view = OpenSprites(window);
        window.Session.SelectAnimation("slash", 1);
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "sprites.png");
        var before = window.Session.Project.ToJson();
        var count = window.Session.Project.Sprites.Count;
        window.Session.AddSprite(SpriteRole.Enemy, 24, 24);
        window.Session.AddFrame(copySelected: true);
        window.Session.AddStep();
        Assert.Equal(count + 1, view.FindControl<ListBox>("SpriteList")!.ItemCount);
        Assert.Equal(2, window.Session.Animation!.Steps.Count);
        for (var i = 0; i < 3; i++) window.Session.Undo();
        Assert.Equal(before, window.Session.Project.ToJson());
        while (window.Session.Sprite is not null) window.Session.DeleteSprite();
        Assert.True(view.FindControl<TextBlock>("EmptyText")!.IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Fighting_settings_and_pickups_are_edited_and_undone() => OnWindow(window =>
    {
        var session = window.Session;
        var before = session.Project.ToJson();
        window.FindControl<ComboBox>("PickupBox")!.SelectedItem = Pickup.Potion;
        Assert.Equal(Pickup.Potion, session.Tile.Pickup);
        session.AddTile(copySelected: true);
        Assert.Equal(Pickup.Potion, session.Tile.Pickup);
        window.FindControl<CheckBox>("BehaviourBox")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "pickups.png");

        var view = OpenSprites(window);
        session.SelectSprite(session.Project.Sprites.FindIndex(s => s.Role == SpriteRole.Enemy));
        T Control<T>(string name) where T : Control => view.FindControl<T>(name)!;
        Control<ComboBox>("BehaviourBox").SelectedItem = Behaviour.Jump;
        Control<NumericUpDown>("Health").Value = 5;
        Control<NumericUpDown>("Damage").Value = 3;
        Control<NumericUpDown>("Points").Value = 125;
        Dispatcher.UIThread.RunJobs();
        var sprite = session.Sprite!;
        Assert.Equal((Behaviour.Jump, 5, 3, 120), (sprite.Behaviour, sprite.Health, sprite.Damage, sprite.Points));
        Assert.Equal(120, Control<NumericUpDown>("Points").Value);
        Screenshot(window, "enemy.png");
        Control<ComboBox>("BehaviourBox").SelectedItem = Behaviour.Swing;
        Assert.False(Control<StackPanel>("FightPanel").IsVisible);
        session.SelectSprite(0);
        Assert.False(Control<StackPanel>("EnemyPanel").IsVisible);
        while (session.Project.ToJson() != before) session.Undo();
        return Task.CompletedTask;
    });

    private sealed class SilentPlayer : ISoundPlayer
    {
        public List<int> Played { get; } = [];
        public void Play(byte[] wav) => Played.Add(wav.Length);
        public void Stop() { }
    }

    [Fact]
    public Task Sounds_are_imported_shaped_and_played() => OnWindow(window =>
    {
        window.FindControl<TabControl>("Tabs")!.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        var (view, session, player) = (window.FindControl<SoundView>("Sound")!, window.Session, new SilentPlayer());
        view.Player = player;
        T Control<T>(string name) where T : Control => view.FindControl<T>(name)!;
        void Click(string name) => Control<Button>(name).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var before = session.Project.ToJson();
        Control<ComboBox>("EffectBox").SelectedItem = SoundEvent.BeatEnemy;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "sound.png");
        Assert.Equal(before, session.Project.ToJson());

        // Drag along the volume row: one undo step
        var steps = session.Effect.ToList();
        var volume = EffectCanvas.Gap * 2 + EffectCanvas.PitchHeight;
        Drag(window, Control<EffectCanvas>("Shape"), new Point(5, volume + 2), new Point(65, volume + 2));
        Assert.All(session.Effect.Take(4), s => Assert.Equal(15, s.Volume));
        Assert.Equal(steps[0].Tone, session.Effect[0].Tone);
        session.Undo();
        Assert.Equal(before, session.Project.ToJson());
        Drag(window, Control<EffectCanvas>("Shape"), new Point(5, EffectCanvas.Gap + EffectCanvas.PitchHeight - 1), new Point(6, EffectCanvas.Gap + EffectCanvas.PitchHeight - 1));
        Assert.Equal(0, session.Effect[0].Tone);
        Control<NumericUpDown>("StepCount").Value = 9;
        Assert.Equal(9, session.Effect.Count);

        foreach (var name in new[] { "PlayTitle", "PlayTitleBeeper", "PlayLevel", "PlayEffect", "PlayEffectBeeper" }) Click(name);
        Assert.Equal(5, player.Played.Count);
        Click("RemoveTitle");
        Assert.Null(session.Project.TitleTune);
        Assert.False(Control<Button>("PlayTitle").IsEnabled);
        view.Import(Path.Combine(SoundTests.Root(), "samples", "music", "level.ym"), title: true);
        Assert.Equal("Into the Ruins", session.Project.TitleTune!.Name);
        view.Import(Path.Combine(SoundTests.Root(), "env.sh"), title: true);
        Assert.Contains("not a YM or PSG", window.FindControl<TextBox>("Log")!.Text);
        Assert.Equal("Into the Ruins", session.Project.TitleTune!.Name);
        while (session.CanUndo) session.Undo();
        Assert.Equal(before, session.Project.ToJson());
        return Task.CompletedTask;
    });

    [Fact]
    public Task Looking_at_every_sprite_changes_nothing() => OnWindow(window =>
    {
        OpenSprites(window);
        for (var i = 0; i < window.Session.Project.Sprites.Count; i++)
        {
            window.Session.SelectSprite(i);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.False(window.Session.IsDirty);
        Assert.False(window.Session.CanUndo);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_bad_file_is_reported_and_the_editor_stays_open()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "not json");
        return OnWindow(window =>
        {
            Assert.Contains("Could not open", window.FindControl<TextBox>("Log")!.Text);
            return Task.CompletedTask;
        }, path);
    }

    [Fact]
    public Task Shortcuts_use_Command_on_a_Mac_and_Control_elsewhere() => OnWindow(window =>
    {
        var mac = MainWindow.Shortcuts(mac: true);
        Assert.Equal((new KeyGesture(Key.O, KeyModifiers.Meta), new KeyGesture(Key.S, KeyModifiers.Meta),
            new KeyGesture(Key.Z, KeyModifiers.Meta), new KeyGesture(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift)), mac);
        var other = MainWindow.Shortcuts(mac: false);
        Assert.Equal((new KeyGesture(Key.O, KeyModifiers.Control), new KeyGesture(Key.S, KeyModifiers.Control),
            new KeyGesture(Key.Z, KeyModifiers.Control), new KeyGesture(Key.Y, KeyModifiers.Control)), other);
        Assert.Equal(MainWindow.Shortcuts(OperatingSystem.IsMacOS()).Undo, window.FindControl<Button>("UndoButton")!.HotKey);
        return Task.CompletedTask;
    });

    [Fact]
    public void Finder_options_are_not_mistaken_for_a_project_file()
    {
        Assert.Null(App.App.InitialProject(null));
        Assert.Null(App.App.InitialProject([]));
        Assert.Null(App.App.InitialProject(["-psn_0_12345"]));
        Assert.Null(App.App.InitialProject(["-NSDocumentRevisionsDebugMode", "YES"]));
        Assert.Equal("game.json", App.App.InitialProject(["game.json"]));
        Assert.Equal("game.json", App.App.InitialProject(["-psn_0_12345", "-AppleLanguages", "(en-GB)", "game.json"]));
    }

    internal static void Screenshot(MainWindow window, string name)
    {
        if (Environment.GetEnvironmentVariable("STUDIO_SCREENSHOTS") is not { } folder) return;
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name));
        window.CaptureRenderedFrame()!.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
