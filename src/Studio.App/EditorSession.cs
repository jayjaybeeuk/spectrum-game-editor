using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.App;

/// <summary>What the mouse does on the map.</summary>
public enum MapTool { Tiles, Blocks, Enemies, Start }

/// <summary>The open project, its undo history and its latest compile. Holds no UI types.</summary>
public sealed class EditorSession
{
    private const int UndoLimit = 200;
    private readonly List<string> _undo = [];
    private readonly Stack<string> _redo = new();
    private string _saved;

    public EditorSession(GameProject project)
    {
        Project = project;
        Level = LevelCompiler.Compile(project);
        SpriteBytes = SpriteCompiler.Compile(project).Bytes;
        Problems = LevelChecker.Check(project);
        _saved = project.ToJson();
    }

    public event Action? Changed;

    public GameProject Project { get; private set; }
    public CompiledLevel Level { get; private set; }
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
    public EnemySpawn? Enemy => Project.Enemies.ElementAtOrDefault(SelectedEnemy);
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
    public bool IsDirty => Project.ToJson() != _saved;

    public static EditorSession Open(string path) => new(GameProject.Load(path)) { Path = path };

    public void Save(string path)
    {
        Project.Save(path);
        Path = path;
        _saved = Project.ToJson();
        Changed?.Invoke();
    }

    public void Select(int tile)
    {
        SelectedTile = Math.Clamp(tile, 0, Project.Tiles.Count - 1);
        Changed?.Invoke();
    }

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
        });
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
            if (c >= Project.Map.Columns || Project.Map[c, r] == block.Tiles[i]) continue;
            Project.Map[c, r] = block.Tiles[i];
            changed = true;
        }
        if (changed) Touch();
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
        for (var i = Project.Enemies.Count - 1; i >= 0; i--)
        {
            var (enemy, sprite) = (Project.Enemies[i], Project.Sprites[Project.Enemies[i].Sprite]);
            if (Math.Abs(column - enemy.At.Column) <= sprite.Width / 16 && row <= enemy.At.Row && row > enemy.At.Row - sprite.Height / 8)
                return i;
        }
        return null;
    }

    /// <summary>Returns false if there is no enemy sprite to place, or no room for more.</summary>
    public bool AddEnemy(Cell at)
    {
        if (Project.Sprites.ElementAtOrDefault(EnemySprite)?.Role != SpriteRole.Enemy || Project.Enemies.Count >= EngineFormat.MaxEnemies) return false;
        Edit(() =>
        {
            Project.Enemies.Add(new EnemySpawn(EnemySprite, at, 3, 3));
            SelectedEnemy = Project.Enemies.Count - 1;
        });
        return true;
    }

    /// <summary>Changes the selected enemy. Call BeginEdit first.</summary>
    public void ChangeEnemy(Func<EnemySpawn, EnemySpawn> change)
    {
        if (Enemy is not { } enemy || change(enemy) is not { } changed || changed == enemy) return;
        Project.Enemies[SelectedEnemy] = changed;
        TouchSprites();
    }

    public void DeleteEnemy()
    {
        if (Enemy is not null) EditSprites(() => Project.Enemies.RemoveAt(SelectedEnemy));
    }

    /// <summary>Call BeginEdit first.</summary>
    public void MoveStart(Cell at)
    {
        if (Project.Start == at) return;
        Project.Start = at;
        TouchSprites();
    }

    private void KeepLevelSelectionValid()
    {
        SelectedBlock = Math.Clamp(SelectedBlock, 0, Math.Max(0, Project.Blocks.Count - 1));
        SelectedEnemy = Math.Clamp(SelectedEnemy, 0, Math.Max(0, Project.Enemies.Count - 1));
        if (Project.Sprites.ElementAtOrDefault(EnemySprite)?.Role != SpriteRole.Enemy)
            EnemySprite = Math.Max(0, Project.Sprites.FindIndex(s => s.Role == SpriteRole.Enemy));
    }

    /// <summary>Call once before a change; a whole mouse stroke then undoes in one step.</summary>
    public void BeginEdit()
    {
        var state = Project.ToJson();
        if (_undo.Count > 0 && _undo[^1] == state) return;
        _undo.Add(state);
        if (_undo.Count > UndoLimit) _undo.RemoveAt(0);
        _redo.Clear();
    }

    public void Touch()
    {
        Level = LevelCompiler.Compile(Project);
        TouchSprites();
    }

    public void TouchSprites()
    {
        KeepSpriteSelectionValid();
        KeepLevelSelectionValid();
        Problems = LevelChecker.Check(Project);
        SpriteBytes = SpriteCompiler.Compile(Project).Bytes;
        Changed?.Invoke();
    }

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
        sprite.Frames.Add(new SpriteFrame(width, height));
        foreach (var name in SpriteAnimation.NamesFor(role))
            sprite.Animations.Add(new SpriteAnimation { Name = name, Steps = { new AnimationStep(0, 4) } });
        Project.Sprites.Add(sprite);
        (SelectedSprite, SelectedFrame) = (Project.Sprites.Count - 1, 0);
    });

    /// <summary>Also removes the enemies that use the sprite.</summary>
    public void DeleteSprite()
    {
        if (Sprite is not { } sprite) return;
        var gone = SelectedSprite;
        EditSprites(() =>
        {
            Project.Sprites.Remove(sprite);
            Project.Enemies.RemoveAll(e => e.Sprite == gone);
            for (var i = 0; i < Project.Enemies.Count; i++)
                if (Project.Enemies[i].Sprite > gone) Project.Enemies[i] = Project.Enemies[i] with { Sprite = Project.Enemies[i].Sprite - 1 };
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

    public void EditSprites(Action change)
    {
        BeginEdit();
        change();
        TouchSprites();
    }

    public void Edit(Action change)
    {
        BeginEdit();
        change();
        Touch();
    }

    public void Undo()
    {
        var current = Project.ToJson();
        // A click that changed nothing leaves an identical state behind; skip over it.
        while (_undo.Count > 0 && _undo[^1] == current) _undo.RemoveAt(_undo.Count - 1);
        if (_undo.Count == 0) { Changed?.Invoke(); return; }
        _redo.Push(current);
        var state = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(state);
    }

    public void Redo()
    {
        if (!_redo.TryPop(out var state)) return;
        _undo.Add(Project.ToJson());
        Restore(state);
    }

    private void Restore(string state)
    {
        Project = GameProject.FromJson(state);
        SelectedTile = Math.Min(SelectedTile, Project.Tiles.Count - 1);
        Touch();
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
        if (columns == Project.Map.Columns) return;
        Edit(() =>
        {
            var old = Project.Map;
            var map = new TileMap(columns);
            for (var r = 0; r < TileMap.Rows; r++)
                for (var c = 0; c < Math.Min(columns, old.Columns); c++)
                    map[c, r] = old[c, r];
            Project.Map = map;
            Project.Enemies.RemoveAll(e => e.At.Column >= columns);
            if (Project.Start.Column >= columns) Project.Start = Project.Start with { Column = columns - 1 };
        });
    }
}
