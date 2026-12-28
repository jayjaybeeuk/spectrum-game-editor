using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.App;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType ProjectType = new("Spectrum Studio project") { Patterns = ["*.json"] };
    private readonly List<(TileFlags Flag, CheckBox Box)> _flags = [];
    private readonly Dictionary<MapTool, RadioButton> _tools;
    private bool _refreshing;
    private bool _closeConfirmed;

    /// <summary>What the title bar and borders add to the window's own size, at most.</summary>
    private static readonly Size Frame = new(16, 40);
    private const int PauseBeforeMeasuring = 250; // milliseconds
    private bool _measuring;
    private int _measured;

    public MainWindow() : this(null) { }

    public MainWindow(string? path)
    {
        InitializeComponent();
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen) FitTo(screen.WorkingArea.Size.ToSize(screen.Scaling));
        (OpenButton.HotKey, SaveButton.HotKey, UndoButton.HotKey, RedoButton.HotKey) = Shortcuts(OperatingSystem.IsMacOS());
        Session = new EditorSession(DemoProject.Create());

        NewButton.Click += async (_, _) => { if (await ConfirmDiscard()) Use(new EditorSession(DemoProject.CreateEmpty())); };
        OpenButton.Click += async (_, _) => await Open();
        SaveButton.Click += async (_, _) => await Save(Session.Path);
        SaveAsButton.Click += async (_, _) => await Save(null);
        UndoButton.Click += (_, _) => Session.Undo();
        RedoButton.Click += (_, _) => Session.Redo();
        BuildButton.Click += async (_, _) => await Build();
        RunButton.Click += async (_, _) => await BuildAndRun();
        TestLevelButton.Click += async (_, _) => await BuildAndRun(testLevel: true);
        EmulatorButton.Click += async (_, _) => await ChooseEmulator();
        AddTileButton.Click += (_, _) => Session.AddTile(copySelected: false);
        CopyTileButton.Click += (_, _) => Session.AddTile(copySelected: true);

        MapWidth.Minimum = EngineFormat.WindowColumns;
        MapWidth.Maximum = EngineFormat.MaxMapColumns;
        MapWidth.ValueChanged += (_, _) => { if (!_refreshing && MapWidth.Value is { } value) Session.ResizeMap((int)value); };
        ProjectName.MaxLength = EngineFormat.MaxTitleLength;
        ProjectName.TextChanged += (_, _) => Rename(ProjectName.Text, Session.Project.Name, name => Session.Project.Name = name);
        LevelName.MaxLength = GameLevel.MaxNameLength;
        LevelName.TextChanged += (_, _) => Rename(LevelName.Text, Session.Level.Name, name => Session.Level.Name = name);
        LevelBox.SelectionChanged += (_, _) => { if (!_refreshing && LevelBox.SelectedIndex >= 0) Session.SelectLevel(LevelBox.SelectedIndex); };
        AddLevelButton.Click += (_, _) => Session.AddLevel(copySelected: false);
        CopyLevelButton.Click += (_, _) => Session.AddLevel(copySelected: true);
        DeleteLevelButton.Click += (_, _) => Session.DeleteLevel();
        EarlierButton.Click += (_, _) => Session.MoveLevel(-1);
        LaterButton.Click += (_, _) => Session.MoveLevel(1);
        TileName.TextChanged += (_, _) => Rename(TileName.Text, Session.Tile.Name, name => Session.Tile.Name = name);
        GridBox.IsCheckedChanged += (_, _) => Map.ShowGrid = GridBox.IsChecked == true;
        BehaviourBox.IsCheckedChanged += (_, _) => Map.ShowBehaviour = BehaviourBox.IsChecked == true;
        _tools = new() { [MapTool.Tiles] = TilesTool, [MapTool.Blocks] = BlocksTool, [MapTool.Enemies] = EnemiesTool, [MapTool.Start] = StartTool };
        foreach (var (tool, button) in _tools)
            button.IsCheckedChanged += (_, _) => { if (!_refreshing && button.IsChecked == true) Session.SelectTool(tool); };
        AddBlockButton.Click += (_, _) => Session.AddBlock();
        DeleteBlockButton.Click += (_, _) => Session.DeleteBlock();
        BlockName.TextChanged += (_, _) => { if (Session.Block is { } block) Rename(BlockName.Text, block.Name, name => block.Name = name); };
        EnemyKind.SelectionChanged += (_, _) =>
        {
            if (_refreshing || EnemyKind.SelectedItem is not ComboBoxItem { Tag: int sprite }) return;
            Session.SelectEnemySprite(sprite);
        };
        PatrolLeft.ValueChanged += (_, _) => SetPatrol(enemy => enemy with { Left = (int)(PatrolLeft.Value ?? enemy.Left) });
        PatrolRight.ValueChanged += (_, _) => SetPatrol(enemy => enemy with { Right = (int)(PatrolRight.Value ?? enemy.Right) });
        BrightBox.IsCheckedChanged += (_, _) => SetAttribute(bright: BrightBox.IsChecked == true);
        Map.Hovered += (column, row) => HoverText.Text = $"Column {column}, row {row}";

        PickupLabel.Foreground = new SolidColorBrush(MapCanvas.PickupColour);
        PickupBox.ItemsSource = Enum.GetValues<Pickup>();
        PickupBox.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && PickupBox.SelectedItem is Pickup pickup && pickup != Session.Tile.Pickup) Session.SetPickup(pickup);
        };
        foreach (var flag in Enum.GetValues<TileFlags>().Where(f => f != TileFlags.None))
        {
            var colour = new SolidColorBrush(MapCanvas.BehaviourColour(flag));
            var box = new CheckBox { Content = new TextBlock { Text = flag.ToString(), Foreground = colour }, Width = 88 };
            box.IsCheckedChanged += (_, _) =>
            {
                if (!_refreshing) Session.SetFlag(flag, box.IsChecked == true);
            };
            _flags.Add((flag, box));
            FlagBoxes.Children.Add(box);
        }
        for (var colour = 0; colour < 8; colour++)
        {
            var value = colour;
            InkSwatches.Children.Add(Swatch(() => SetAttribute(ink: value)));
            PaperSwatches.Children.Add(Swatch(() => SetAttribute(paper: value)));
        }

        Closing += async (_, e) =>
        {
            if (_closeConfirmed || !Session.IsDirty) return;
            e.Cancel = true;
            if (!await ConfirmDiscard()) return;
            _closeConfirmed = true;
            Close();
        };

        MemoryButton.Click += (_, _) => Tabs.SelectedItem = MemoryTab;
        Sound.Report = TitlePicture.Report = message => Log.Text = message;
        Use(Session);
        if (path is not null) OpenPath(path);
    }

    /// <summary>A short window gives the map more room: a smaller log, and tiles at two thirds of the size.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var small = e.NewSize.Height < 760;
        Map.Zoom = small ? 2 : 3;
        Log.Height = small ? 40 : 72;
    }

    /// <summary>Opens no larger than the screen, less its taskbar.</summary>
    public void FitTo(Size available)
    {
        Width = Math.Min(Width, Math.Max(MinWidth, available.Width - Frame.Width));
        Height = Math.Min(Height, Math.Max(MinHeight, available.Height - Frame.Height));
    }

    public static (KeyGesture Open, KeyGesture Save, KeyGesture Undo, KeyGesture Redo) Shortcuts(bool mac)
    {
        var command = mac ? KeyModifiers.Meta : KeyModifiers.Control;
        return (new(Key.O, command), new(Key.S, command), new(Key.Z, command),
            mac ? new(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift) : new(Key.Y, KeyModifiers.Control));
    }

    public EditorSession Session { get; private set; }

    /// <summary>What the project took when it was last measured. Null until then.</summary>
    public GameMemory? Memory { get; private set; }

    private static Border Swatch(Action choose)
    {
        var swatch = new Border { Width = 28, Height = 24, BorderThickness = new(2), Cursor = new Cursor(StandardCursorType.Hand) };
        swatch.PointerPressed += (_, _) => choose();
        return swatch;
    }

    public void Use(EditorSession session)
    {
        Session.Changed -= Refresh;
        Session = session;
        Memory = null;
        TileEditor.Session = Palette.Session = Map.Session = Blocks.Session = BlockEditor.Session = session;
        Sprites.Session = session;
        Sound.Session = session;
        TitlePicture.Session = session;
        session.Changed += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        _refreshing = true;
        var (tile, level) = (Session.Tile, Session.Compiled);
        if (TileName.Text != tile.Name) TileName.Text = tile.Name;
        if (ProjectName.Text != Session.Project.Name) ProjectName.Text = Session.Project.Name;
        MapWidth.Value = Session.Level.Map.Columns;
        RefreshLevels();
        BrightBox.IsChecked = tile.Attribute.Bright;
        foreach (var (flag, box) in _flags) box.IsChecked = tile.Flags.HasFlag(flag);
        PickupBox.SelectedItem = tile.Pickup;
        PaintSwatches(InkSwatches, tile.Attribute.Ink);
        PaintSwatches(PaperSwatches, tile.Attribute.Paper);

        PairText.Text = $"Tile pairs {level.PairCount} / {EngineFormat.MaxPairs}";
        MemoryView.Fill(PairMeter, new(level.PairCount, EngineFormat.MaxPairs));
        PairText.Foreground = level.FitsPairBudget ? Brushes.White : Brushes.OrangeRed;
        ClashText.Text = level.Clashes.Count switch
        {
            0 => "No colour clashes",
            1 => $"1 colour clash: {level.Clashes[0].Reason}",
            var n => $"{n} colour clashes. First: {level.Clashes[0].Reason}",
        };
        ToolTip.SetTip(ClashText, ClashText.Text);
        ClashText.Foreground = level.Clashes.Count == 0 ? Brushes.White : Brushes.Magenta;
        RefreshMemory();
        RefreshLevelTools();
        UndoButton.IsEnabled = Session.CanUndo;
        RedoButton.IsEnabled = Session.CanRedo;
        Title = $"{Path.GetFileName(Session.Path) ?? "Unsaved project"}{(Session.IsDirty ? " *" : "")} - Spectrum Studio";
        _refreshing = false;
    }

    /// <summary>This level's figures are always right. The 128K's follow once they have been measured.</summary>
    private void RefreshMemory()
    {
        var sprites = new MemoryUse(Session.SpriteBytes, EngineFormat.SpriteSpace);
        SpriteText.Text = $"Sprites {sprites.Percent}%";
        SpriteText.Foreground = sprites.Fits ? Brushes.White : Brushes.OrangeRed;
        MemoryView.Fill(SpriteMeter, sprites);
        BankText.Text = Memory is { } memory ? $"128K {memory.Banks.Percent}%" : "128K …";
        BankText.Foreground = Memory?.Banks.Fits != false ? Brushes.White : Brushes.OrangeRed;
        if (Memory is not null) MemoryView.Fill(BankMeter, Memory.Banks);
        ToolTip.SetTip(MemoryButton, $"This level's sprites: {MemoryView.Describe(sprites, "bytes")}"
            + (Memory is null ? "" : $"\n128K levels, music and title picture: {MemoryView.Describe(Memory.Banks, "bytes")}"));
        var upToDate = _measured == Session.Version(Parts.All);
        MemoryUsage.Show(Memory, upToDate);
        if (!upToDate) MeasureMemory();
    }

    /// <summary>Packing the levels takes a moment, so it waits for a pause in the editing and then runs in the background, once at a time.</summary>
    private async void MeasureMemory()
    {
        if (_measuring) return;
        _measuring = true;
        for (var version = 0; _measured != Session.Version(Parts.All);)
        {
            while (version != Session.Version(Parts.All))
            {
                version = Session.Version(Parts.All);
                await Task.Delay(PauseBeforeMeasuring);
            }
            var project = Session.Project.ToJson(); // a copy, because the editing goes on
            var memory = await Task.Run(() => GameMemory.Measure(GameProject.FromJson(project)));
            if (version == Session.Version(Parts.All)) (_measured, Memory) = (version, memory);
        }
        _measuring = false;
        RefreshMemory();
    }

    private void RefreshLevels()
    {
        FillLevels(LevelBox, Session);
        if (LevelName.Text != Session.Level.Name) LevelName.Text = Session.Level.Name;
        var (at, count) = (Session.SelectedLevel, Session.Project.Levels.Count);
        AddLevelButton.IsEnabled = CopyLevelButton.IsEnabled = count < GameProject.MaxLevels;
        DeleteLevelButton.IsEnabled = count > 1;
        EarlierButton.IsEnabled = at > 0;
        LaterButton.IsEnabled = at < count - 1;
        TestLevelButton.IsVisible = count > 1;
    }

    /// <summary>Lists the levels in the order they are played, with the open one selected.</summary>
    internal static void FillLevels(ComboBox box, EditorSession session)
    {
        var names = session.Project.Levels.Select((level, i) => $"{i + 1}. {(string.IsNullOrWhiteSpace(level.Name) ? session.Project.Name : level.Name)}").ToList();
        if (!box.Items.OfType<string>().SequenceEqual(names))
        {
            box.Items.Clear();
            foreach (var name in names) box.Items.Add(name);
        }
        box.SelectedIndex = session.SelectedLevel;
    }

    private void RefreshLevelTools()
    {
        _tools[Session.Tool].IsChecked = true;
        ToolHint.Text = Session.Tool switch
        {
            MapTool.Blocks => "Left button stamps the selected block. To change a block, choose a tile and click one of the block's quarters.",
            MapTool.Enemies => "Left button places an enemy, or selects and drags one. Right button deletes it. Orange lines show patrols. A boss needs a level to itself.",
            MapTool.Start => "Left button moves the player's start. The player stands on the bottom edge of the cell.",
            _ => "Left button paints, right button picks a tile. Dashed lines mark one screen width. Magenta marks a colour clash.",
        };
        EnemyPanel.IsVisible = Session.Tool == MapTool.Enemies;
        WidthPanel.IsVisible = !EnemyPanel.IsVisible;
        var enemies = Session.Project.Sprites.Select((sprite, index) => (sprite, index)).Where(s => s.sprite.IsFoe).ToList();
        if (!EnemyKind.Items.OfType<ComboBoxItem>().Select(i => ((int)i.Tag!, (string)i.Content!)).SequenceEqual(enemies.Select(e => (e.index, e.sprite.Name))))
        {
            EnemyKind.Items.Clear();
            foreach (var (sprite, index) in enemies) EnemyKind.Items.Add(new ComboBoxItem { Content = sprite.Name, Tag = index });
        }
        EnemyKind.SelectedIndex = enemies.FindIndex(e => e.index == Session.EnemySprite);
        PatrolLeft.IsEnabled = PatrolRight.IsEnabled = Session.Enemy is not null;
        PatrolLeft.Value = Session.Enemy?.Left ?? 0;
        PatrolRight.Value = Session.Enemy?.Right ?? 0;
        var block = Session.Block;
        BlockName.IsEnabled = DeleteBlockButton.IsEnabled = block is not null;
        if (BlockName.Text != (block?.Name ?? "")) BlockName.Text = block?.Name ?? "";
        ProblemText.Text = Session.Problems.Count == 0 ? "No problems found" : string.Join('\n', Session.Problems.Select(p => p.Message));
        ProblemText.Foreground = Session.Problems.Count == 0 ? Brushes.White : Session.Problems.Any(p => p.StopsBuild) ? Brushes.OrangeRed : Brushes.Orange;
    }

    private void SetPatrol(Func<EnemySpawn, EnemySpawn> change)
    {
        if (_refreshing) return;
        Session.BeginEdit();
        Session.ChangeEnemy(change);
    }

    private void PaintSwatches(StackPanel panel, int selected)
    {
        for (var i = 0; i < panel.Children.Count; i++)
        {
            var swatch = (Border)panel.Children[i];
            swatch.Background = new SolidColorBrush(ZxAttribute.Rgb(i, Session.Tile.Attribute.Bright));
            swatch.BorderBrush = i == selected ? Brushes.White : Brushes.DimGray;
        }
    }

    private void SetAttribute(int? ink = null, int? paper = null, bool? bright = null)
    {
        if (_refreshing) return;
        var old = Session.Tile.Attribute;
        var attribute = new ZxAttribute(ink ?? old.Ink, paper ?? old.Paper, bright ?? old.Bright);
        if (attribute != old) Session.Edit(() => Session.Tile.Attribute = attribute);
    }

    private void Rename(string? text, string current, Action<string> set)
    {
        if (_refreshing || text is null || text == current) return;
        Session.Edit(() => set(text));
    }

    private async Task Open()
    {
        if (!await ConfirmDiscard()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [ProjectType] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) OpenPath(path);
    }

    private void OpenPath(string path)
    {
        try { Use(EditorSession.Open(path)); }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException
                                      or ArgumentException or FormatException or UnauthorizedAccessException)
        {
            Log.Text = $"Could not open {path}: {e.Message}";
        }
    }

    private async Task<bool> Save(string? path)
    {
        path ??= (await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            DefaultExtension = "json", SuggestedFileName = "game.json", FileTypeChoices = [ProjectType],
        }))?.TryGetLocalPath();
        if (path is null) return false;
        try
        {
            Session.Save(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Text = $"Could not save {path}: {e.Message}";
            return false;
        }
    }

    /// <param name="testLevel">Make a game that starts at the open level, in a folder of its own.</param>
    public async Task<BuildResult?> Build(bool testLevel = false)
    {
        // The tape goes in a "build" folder beside the project, so the project needs a home first.
        if (Session.Path is null && !await Save(null)) return null;
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Session.Path!))!, "build");
        var first = testLevel ? Session.SelectedLevel : 0;
        if (testLevel) folder = Path.Combine(folder, "test");
        var project = GameProject.FromJson(Session.Project.ToJson());
        BuildButton.IsEnabled = RunButton.IsEnabled = TestLevelButton.IsEnabled = false;
        Log.Text = "Building...";
        try
        {
            var result = await Task.Run(() => GameBuilder.Build(project, folder, firstLevel: first));
            Log.Text = string.Join('\n', result.Messages);
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or System.ComponentModel.Win32Exception)
        {
            Log.Text = $"Build failed: {e.Message}";
            return null;
        }
        finally
        {
            BuildButton.IsEnabled = RunButton.IsEnabled = TestLevelButton.IsEnabled = true;
        }
    }

    private async Task BuildAndRun(bool testLevel = false)
    {
        if (await Build(testLevel) is not { Success: true } result) return;
        if (!Emulator.IsConfigured && !await ChooseEmulator())
        {
            Log.Text += "\nNo emulator chosen, so the tape was built but not started.";
            return;
        }
        try { Emulator.Launch(result.TapPath); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Text += $"\nCould not start the emulator: {e.Message}";
        }
    }

    private async Task<bool> ChooseEmulator()
    {
        const string title = "Choose your Spectrum emulator";
        IReadOnlyList<IStorageItem> chosen = OperatingSystem.IsMacOS() // where an application is a folder, which the file picker leaves out
            ? await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                { Title = title, SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync("/Applications") })
            : await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title });
        if (chosen.FirstOrDefault()?.TryGetLocalPath() is not { } path) return false;
        if (OperatingSystem.IsMacOS())
        {
            if (Emulator.MacAppAt(path) is not { } app)
            {
                Log.Text = $"{path} is not an application. Choose one whose name ends in .app.";
                return false;
            }
            path = app;
        }
        UseEmulator(path);
        return true;
    }

    public void UseEmulator(string path)
    {
        try
        {
            Emulator.Path = path;
            Log.Text = $"Emulator set to {path}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Text = $"Emulator set to {path} until you close the studio. The choice could not be saved: {e.Message}";
        }
    }

    /// <summary>Returns true when it is safe to replace the open project.</summary>
    private async Task<bool> ConfirmDiscard()
    {
        if (!Session.IsDirty) return true;
        var dialog = new Window
        {
            Title = "Unsaved changes", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        Button Choice(string text, string result)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => dialog.Close(result);
            return button;
        }
        dialog.Content = new StackPanel
        {
            Margin = new(20), Spacing = 16,
            Children =
            {
                new TextBlock { Text = "Save your changes first?" },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { Choice("Save", "save"), Choice("Don't save", "discard"), Choice("Cancel", "cancel") },
                },
            },
        };
        return await dialog.ShowDialog<string?>(this) switch
        {
            "save" => await Save(Session.Path),
            "discard" => true,
            _ => false,
        };
    }
}
