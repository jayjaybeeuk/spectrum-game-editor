using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.App;

/// <summary>What the mouse does on the map.</summary>
public enum MapTool { Tiles, Blocks, Enemies, Start }

/// <summary>Parts of a project that are compiled, checked and drawn separately.</summary>
[Flags]
public enum Parts
{
    Tiles = 1, Map = 2,
    /// <summary>The player's start and the enemies.</summary>
    Placing = 4,
    Sprites = 8, Sound = 16,
    /// <summary>The title picture.</summary>
    Picture = 32, All = 63,
}

/// <summary>The open project, its undo history and its latest compile. Holds no UI types.</summary>
public sealed class EditorSession
{
    private const int UndoLimit = 200;
    private readonly List<State> _undo = [];
    private readonly Stack<State> _redo = new();
    private readonly Dictionary<GameLevel, IReadOnlyList<LevelProblem>> _checked = [];
    private static int _lastNumber;
    private readonly int[] _versions = new int[6]; // one for each of the Parts
    private int _revision, _saved;
    private (int Version, string Enemies) _measured;
    private int _measuredBytes;

    /// <param name="Level">The one that was being edited.</param>
    /// <param name="Revision">Two states with the same number are the same.</param>
    private sealed record State(string Project, int Level, int Revision);

    public EditorSession(GameProject project)
    {
        Project = project;
        _saved = _revision = NextNumber();
        MarkChanged(Parts.All);
        Compiled = LevelCompiler.Compile(project, Level);
        SpriteBytes = MeasureSprites();
        Problems = CheckLevels();
    }

    public event Action? Changed;

    public GameProject Project { get; private set; }
    /// <summary>The level being edited, counting from 0.</summary>
    public int SelectedLevel { get; private set; }
    public GameLevel Level => Project.Levels[SelectedLevel];
    public CompiledLevel Compiled { get; private set; }
    public string? Path { get; private set; }
    public int SelectedTile { get; private set; }
    public Tile Tile => Project.Tiles[SelectedTile];
    public int SpriteBytes { get; private set; }
    public IReadOnlyList<LevelProblem> Problems { get; private set; }
    public MapTool Tool { get; private set; }
    public int SelectedBlock { get; private set; }
    public Block? Block => Project.Blocks.ElementAtOrDefault(SelectedBlock);
    /// <summary>The sprite that new enemies get.</summary>
    public int EnemySprite { get; private set; }
    public int SelectedEnemy { get; private set; }
    public EnemySpawn? Enemy => Level.Enemies.ElementAtOrDefault(SelectedEnemy);
    public int SelectedSprite { get; private set; }
    public int SelectedFrame { get; private set; }
    public string SelectedAnimation { get; private set; } = SpriteAnimation.Idle;
    public int SelectedStep { get; private set; }
    public Sprite? Sprite => SelectedSprite < Project.Sprites.Count ? Project.Sprites[SelectedSprite] : null;
    public SpriteFrame? Frame => Sprite?.Frames[SelectedFrame];
    public SpriteAnimation? Animation => Sprite?.Animations.FirstOrDefault(a => a.Name == SelectedAnimation);
    public SoundEvent SelectedEffect { get; private set; }
    public List<SoundStep> Effect => Project.Effects[SelectedEffect];
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool IsDirty => _revision != _saved;

    /// <summary>Goes up when any of these change, and is never the same for two sessions.</summary>
    public int Version(Parts parts) => _versions.Where((_, i) => ((int)parts >> i & 1) != 0).Max();

    private static int NextNumber() => Interlocked.Increment(ref _lastNumber);

    private void MarkChanged(Parts parts)
    {
        var number = NextNumber();
        for (var i = 0; i < _versions.Length; i++)
            if (((int)parts >> i & 1) != 0) _versions[i] = number;
    }

    public static EditorSession Open(string path) => new(GameProject.Load(path)) { Path = path };

    public void Save(string path)
    {
        Project.Save(path);
        Path = path;
        _saved = _revision;
        Changed?.Invoke();
    }

    public void Select(int tile)
    {
        SelectedTile = Math.Clamp(tile, 0, Project.Tiles.Count - 1);
        Changed?.Invoke();
    }

    public void SelectLevel(int level)
    {
        SelectedLevel = Math.Clamp(level, 0, Project.Levels.Count - 1);
        SelectedEnemy = 0;
        Update(Parts.Map | Parts.Placing);
    }

    /// <summary>Adds a level after this one, empty or a copy of it, and opens it.</summary>
    public void AddLevel(bool copySelected)
    {
        if (Project.Levels.Count >= GameProject.MaxLevels) return;
        Edit(() =>
        {
            var level = copySelected ? Level.Copy() : new GameLevel { Name = $"LEVEL {Project.Levels.Count + 1}" };
            if (copySelected) level.Name = $"{level.Name} COPY".Trim() is { Length: <= GameLevel.MaxNameLength } name ? name : level.Name;
            Project.Levels.Insert(++SelectedLevel, level);
            SelectedEnemy = 0;
        });
    }

    public void DeleteLevel()
    {
        if (Project.Levels.Count < 2) return;
        Edit(() =>
        {
            Project.Levels.RemoveAt(SelectedLevel);
            (SelectedLevel, SelectedEnemy) = (Math.Min(SelectedLevel, Project.Levels.Count - 1), 0);
        });
    }

    /// <summary>Changes when the level is played: -1 for one place earlier, 1 for later.</summary>
    public void MoveLevel(int by)
    {
        var to = SelectedLevel + by;
        if (to < 0 || to >= Project.Levels.Count) return;
        Edit(() =>
        {
            (Project.Levels[to], Project.Levels[SelectedLevel]) = (Project.Levels[SelectedLevel], Project.Levels[to]);
            SelectedLevel = to;
        });
    }

    /// <summary>Shifting every frame is slow, so it is done again only for different sprites.</summary>
    private int MeasureSprites()
    {
        var changes = SpriteCompiler.ChangeBytes(Compiled);
        var now = (Version(Parts.Sprites), string.Join(' ', Level.Enemies.Select(e => e.Sprite)));
        if (_measured != now)
        {
            _measured = now;
            _measuredBytes = SpriteCompiler.CompileShared(Project).Size + SpriteCompiler.CompileLevel(Project, Level, Compiled).Size - changes;
        }
        return _measuredBytes + changes;
    }

    /// <summary>This level's problems first, then those of the others.</summary>
    private List<LevelProblem> CheckLevels() =>
    [
        .. Check(Level),
        .. Project.Levels.SelectMany((level, i) => i == SelectedLevel ? []
            : Check(level).Select(p => p with { Message = $"Level {i + 1}: {p.Message}" })),
    ];

    private IReadOnlyList<LevelProblem> Check(GameLevel level) =>
        _checked.TryGetValue(level, out var known) ? known : _checked[level] = LevelChecker.Check(Project, level);

    public void SelectTool(MapTool tool)
    {
        Tool = tool;
        KeepLevelSelectionValid();
        Changed?.Invoke();
    }

    public void SelectBlock(int block)
    {
        SelectedBlock = block;
        SelectTool(MapTool.Blocks);
    }

    public void SelectEffect(SoundEvent effect)
    {
        SelectedEffect = effect;
        Changed?.Invoke();
    }

    /// <summary>New steps copy the last one.</summary>
    public void SetEffectLength(int steps)
    {
        steps = Math.Clamp(steps, 0, SoundStep.MaxSteps);
        if (steps == Effect.Count) return;
        Edit(() =>
        {
            if (steps < Effect.Count) Effect.RemoveRange(steps, Effect.Count - steps);
            while (Effect.Count < steps) Effect.Add(Effect.Count > 0 ? Effect[^1] : new SoundStep(250, 12, 0));
        }, Parts.Sound);
    }

    public void AddBlock() => Edit(() =>
    {
        var block = new Block { Name = $"Block {Project.Blocks.Count + 1}" };
        Array.Fill(block.Tiles, (byte)SelectedTile);
        Project.Blocks.Add(block);
        (SelectedBlock, Tool) = (Project.Blocks.Count - 1, MapTool.Blocks);
    });

    /// <summary>Copies already stamped on the map stay, because the map holds tiles.</summary>
    public void DeleteBlock()
    {
        if (Block is { } block) Edit(() => Project.Blocks.Remove(block));
    }

    /// <summary>Stamps the selected block on the 16x16 square that holds this cell. Call BeginEdit first.</summary>
    public void Stamp(int column, int row)
    {
        if (Block is not { } block) return;
        var (left, top, changed) = (column / Block.Size * Block.Size, row / Block.Size * Block.Size, false);
        for (var i = 0; i < block.Tiles.Length; i++)
        {
            var (c, r) = (left + i % Block.Size, top + i / Block.Size);
            if (c >= Level.Map.Columns || Level.Map[c, r] == block.Tiles[i]) continue;
            Level.Map[c, r] = block.Tiles[i];
            changed = true;
        }
        if (changed) Touch(Parts.Map);
    }

    public void SelectEnemySprite(int sprite)
    {
        EnemySprite = sprite;
        KeepLevelSelectionValid();
        Changed?.Invoke();
    }

    public void SelectEnemy(int enemy)
    {
        SelectedEnemy = enemy;
        if (Enemy is not null) EnemySprite = Enemy.Sprite;
        Changed?.Invoke();
    }

    /// <summary>The enemy drawn over this cell, if any; the last placed wins.</summary>
    public int? EnemyAt(int column, int row)
    {
        for (var i = Level.Enemies.Count - 1; i >= 0; i--)
        {
            var (enemy, sprite) = (Level.Enemies[i], Project.Sprites[Level.Enemies[i].Sprite]);
            if (Math.Abs(column - enemy.At.Column) <= sprite.Width / 16 && row <= enemy.At.Row && row > enemy.At.Row - sprite.Height / 8)
                return i;
        }
        return null;
    }

    /// <summary>Returns false if there is no enemy sprite to place, or no room for more.</summary>
    public bool AddEnemy(Cell at)
    {
        if (Project.Sprites.ElementAtOrDefault(EnemySprite)?.IsFoe != true || Level.Enemies.Count >= EngineFormat.MaxEnemies) return false;
        Edit(() =>
        {
            var patrol = Project.Sprites[EnemySprite].Role == SpriteRole.Boss ? 12 : 3;
            Level.Enemies.Add(new EnemySpawn(EnemySprite, at, patrol, patrol));
            SelectedEnemy = Level.Enemies.Count - 1;
        }, Parts.Placing);
        return true;
    }

    /// <summary>Changes the selected enemy. Call BeginEdit first.</summary>
    public void ChangeEnemy(Func<EnemySpawn, EnemySpawn> change)
    {
        if (Enemy is not { } enemy || change(enemy) is not { } changed || changed == enemy) return;
        Level.Enemies[SelectedEnemy] = changed;
        Touch(Parts.Placing);
    }

    public void DeleteEnemy()
    {
        if (Enemy is not null) Edit(() => Level.Enemies.RemoveAt(SelectedEnemy), Parts.Placing);
    }

    /// <summary>Call BeginEdit first.</summary>
    public void MoveStart(Cell at)
    {
        if (Level.Start == at) return;
        Level.Start = at;
        Touch(Parts.Placing);
    }

    private void KeepLevelSelectionValid()
    {
        SelectedBlock = Math.Clamp(SelectedBlock, 0, Math.Max(0, Project.Blocks.Count - 1));
        SelectedEnemy = Math.Clamp(SelectedEnemy, 0, Math.Max(0, Level.Enemies.Count - 1));
        if (Project.Sprites.ElementAtOrDefault(EnemySprite)?.IsFoe != true)
            EnemySprite = Math.Max(0, Project.Sprites.FindIndex(s => s.IsFoe));
    }

    /// <summary>Call once before a change; a whole mouse stroke then undoes in one step.</summary>
    public void BeginEdit()
    {
        if (_undo.Count > 0 && _undo[^1].Revision == _revision) return;
        var state = Project.ToJson();
        if (_undo.Count > 0 && _undo[^1].Project == state) return;
        _undo.Add(new(state, SelectedLevel, _revision));
        if (_undo.Count > UndoLimit) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>Call after changing the project, saying which parts so that only what depends on them is worked out again.</summary>
    public void Touch(Parts parts = Parts.All)
    {
        _revision = NextNumber();
        Update(parts);
    }

    private void Update(Parts parts)
    {
        MarkChanged(parts);
        if ((parts & (Parts.Tiles | Parts.Map)) != 0) Compiled = LevelCompiler.Compile(Project, Level);
        KeepSpriteSelectionValid();
        KeepLevelSelectionValid();
        if ((parts & (Parts.Tiles | Parts.Sprites)) != 0) _checked.Clear(); // every level uses these
        else if ((parts & (Parts.Map | Parts.Placing)) != 0) _checked.Remove(Level);
        if ((parts & ~(Parts.Sound | Parts.Picture)) != 0) (Problems, SpriteBytes) = (CheckLevels(), MeasureSprites());
        Changed?.Invoke();
    }

    /// <summary>A tile cannot vanish both when it is taken and when it is stood on.</summary>
    public void SetPickup(Pickup pickup) => Edit(() =>
    {
        Tile.Pickup = pickup;
        if (pickup != Pickup.None) Tile.Flags &= ~TileFlags.Crumble;
    }, Parts.Tiles);

    public void SetFlag(TileFlags flag, bool on) => Edit(() =>
    {
        Tile.Flags = on ? Tile.Flags | flag : Tile.Flags & ~flag;
        if (on && flag == TileFlags.Crumble) Tile.Pickup = Pickup.None;
    }, Parts.Tiles);

    private void KeepSpriteSelectionValid()
    {
        SelectedSprite = Math.Clamp(SelectedSprite, 0, Math.Max(0, Project.Sprites.Count - 1));
        SelectedFrame = Math.Clamp(SelectedFrame, 0, Math.Max(0, (Sprite?.Frames.Count ?? 1) - 1));
        if (Sprite is { } sprite && !SpriteAnimation.NamesFor(sprite.Role).Contains(SelectedAnimation))
            SelectedAnimation = SpriteAnimation.NamesFor(sprite.Role)[0];
        SelectedStep = Math.Clamp(SelectedStep, 0, Math.Max(0, (Animation?.Steps.Count ?? 1) - 1));
    }

    public void SelectSprite(int sprite, int frame = 0)
    {
        (SelectedSprite, SelectedFrame, SelectedStep) = (sprite, frame, 0);
        KeepSpriteSelectionValid();
        Changed?.Invoke();
    }

    public void SelectAnimation(string name, int step = 0)
    {
        (SelectedAnimation, SelectedStep) = (name, step);
        KeepSpriteSelectionValid();
        if (Animation?.Steps.ElementAtOrDefault(SelectedStep) is { Duration: > 0 } chosen) SelectedFrame = chosen.Frame;
        Changed?.Invoke();
    }

    public void AddSprite(SpriteRole role, int width, int height) => EditSprites(() =>
    {
        var sprite = new Sprite(width, height) { Role = role, Name = $"{role} {Project.Sprites.Count + 1}" };
        if (role == SpriteRole.Boss) (sprite.Health, sprite.Damage, sprite.Points) = (12, 2, 500);
        sprite.Frames.Add(new SpriteFrame(width, height));
        foreach (var name in SpriteAnimation.NamesFor(role))
            sprite.Animations.Add(new SpriteAnimation { Name = name, Steps = { new AnimationStep(0, 4) } });
        Project.Sprites.Add(sprite);
        (SelectedSprite, SelectedFrame) = (Project.Sprites.Count - 1, 0);
    });

    /// <summary>Added at the end, so that enemies already placed keep their sprites.</summary>
    public void DuplicateSprite()
    {
        if (Sprite is not { } sprite) return;
        EditSprites(() =>
        {
            var copy = sprite.Copy();
            if ($"{sprite.Name} copy" is { Length: <= Sprite.MaxNameLength } name) copy.Name = name;
            Project.Sprites.Add(copy);
            SelectedSprite = Project.Sprites.Count - 1;
        });
    }

    public void FlipFrame(bool upsideDown) => ReplaceFrame(f => f.Flipped(upsideDown));

    public void ShiftFrame(int right, int down) => ReplaceFrame(f => f.Shifted(right, down));

    private void ReplaceFrame(Func<SpriteFrame, SpriteFrame> change)
    {
        if (Sprite is not { } sprite || Frame is not { } frame || change(frame) is not { } changed || changed.SameAs(frame)) return;
        EditSprites(() => sprite.Frames[SelectedFrame] = changed);
    }

    /// <summary>Also removes the enemies that use the sprite, from every level.</summary>
    public void DeleteSprite()
    {
        if (Sprite is not { } sprite) return;
        var gone = SelectedSprite;
        Edit(() =>
        {
            Project.Sprites.Remove(sprite);
            if (EnemySprite > gone) EnemySprite--;
            foreach (var enemies in Project.Levels.Select(l => l.Enemies))
            {
                enemies.RemoveAll(e => e.Sprite == gone);
                for (var i = 0; i < enemies.Count; i++)
                    if (enemies[i].Sprite > gone) enemies[i] = enemies[i] with { Sprite = enemies[i].Sprite - 1 };
            }
        });
    }

    public void AddFrame(bool copySelected)
    {
        if (Sprite is not { } sprite || Frame is not { } frame || sprite.Frames.Count >= Sprite.MaxFrames) return;
        // Added at the end, so frame numbers already used by animations stay right.
        EditSprites(() =>
        {
            sprite.Frames.Add(copySelected ? frame.Copy() : new SpriteFrame(sprite.Width, sprite.Height));
            SelectedFrame = sprite.Frames.Count - 1;
        });
    }

    /// <summary>Also removes the frame from animations and renumbers the frames after it.</summary>
    public void DeleteFrame()
    {
        if (Sprite is not { Frames.Count: > 1 } sprite) return;
        var gone = SelectedFrame;
        EditSprites(() =>
        {
            sprite.Frames.RemoveAt(gone);
            foreach (var animation in sprite.Animations)
            {
                animation.Steps.RemoveAll(s => s.Frame == gone);
                for (var i = 0; i < animation.Steps.Count; i++)
                    if (animation.Steps[i].Frame > gone) animation.Steps[i] = animation.Steps[i] with { Frame = animation.Steps[i].Frame - 1 };
            }
        });
    }

    /// <summary>Adds the selected frame after the selected step.</summary>
    public void AddStep()
    {
        if (Sprite is not { } sprite) return;
        EditSprites(() =>
        {
            if (Animation is null) sprite.Animations.Add(new SpriteAnimation { Name = SelectedAnimation });
            var steps = Animation!.Steps;
            var at = steps.Count == 0 ? 0 : SelectedStep + 1;
            steps.Insert(at, new AnimationStep(SelectedFrame, 4));
            SelectedStep = at;
        });
    }

    public void RemoveStep()
    {
        if (Animation is { Steps.Count: > 0 } animation) EditSprites(() => animation.Steps.RemoveAt(SelectedStep));
    }

    public void SetStepDuration(int duration)
    {
        if (Animation is not { Steps.Count: > 0 } animation || animation.Steps[SelectedStep].Duration == duration) return;
        EditSprites(() => animation.Steps[SelectedStep] = animation.Steps[SelectedStep] with
        {
            Duration = Math.Clamp(duration, 1, SpriteAnimation.MaxDuration),
        });
    }

    public void EditSprites(Action change) => Edit(change, Parts.Sprites);

    public void Edit(Action change, Parts parts = Parts.All)
    {
        BeginEdit();
        change();
        Touch(parts);
    }

    public void Undo()
    {
        var current = Project.ToJson();
        // A click that changed nothing leaves an identical state behind; skip over it.
        while (_undo.Count > 0 && _undo[^1].Project == current)
        {
            _revision = _undo[^1].Revision;
            _undo.RemoveAt(_undo.Count - 1);
        }
        if (_undo.Count == 0) { Changed?.Invoke(); return; }
        _redo.Push(new(current, SelectedLevel, _revision));
        var state = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(state);
    }

    public void Redo()
    {
        if (!_redo.TryPop(out var state)) return;
        _undo.Add(new(Project.ToJson(), SelectedLevel, _revision));
        Restore(state);
    }

    private void Restore(State state)
    {
        Project = GameProject.FromJson(state.Project);
        _revision = state.Revision;
        SelectedLevel = Math.Min(state.Level, Project.Levels.Count - 1);
        SelectedTile = Math.Min(SelectedTile, Project.Tiles.Count - 1);
        Update(Parts.All);
    }

    public void AddTile(bool copySelected)
    {
        if (Project.Tiles.Count >= GameProject.MaxTiles) return;
        Edit(() =>
        {
            var tile = new Tile { Name = copySelected ? Tile.Name + " copy" : $"Tile {Project.Tiles.Count}" };
            if (copySelected)
            {
                Tile.Rows.CopyTo(tile.Rows, 0);
                tile.Attribute = Tile.Attribute;
                tile.Flags = Tile.Flags;
                tile.Pickup = Tile.Pickup;
            }
            Project.Tiles.Add(tile);
            SelectedTile = Project.Tiles.Count - 1;
        });
    }

    public void ResizeMap(int columns)
    {
        if (columns == Level.Map.Columns) return;
        Edit(() =>
        {
            var old = Level.Map;
            var map = new TileMap(columns);
            for (var r = 0; r < TileMap.Rows; r++)
                for (var c = 0; c < Math.Min(columns, old.Columns); c++)
                    map[c, r] = old[c, r];
            Level.Map = map;
            Level.Enemies.RemoveAll(e => e.At.Column >= columns);
            if (Level.Start.Column >= columns) Level.Start = Level.Start with { Column = columns - 1 };
        });
    }
}
