namespace Studio.Core.Model;

public enum SpriteRole
{
    Player, Weapon, Enemy,
    /// <summary>A big enemy that has a level to itself. Beating it completes the level.</summary>
    Boss,
    /// <summary>What bosses throw.</summary>
    Shot,
}

/// <summary>How an enemy moves between the ends of its patrol.</summary>
public enum Behaviour
{
    Patrol,
    /// <summary>Bobs up and down.</summary>
    Fly,
    /// <summary>Hops every couple of seconds.</summary>
    Jump,
    /// <summary>Not an enemy but a rope: slows towards each end, does no harm and can be held.</summary>
    Swing,
}

public enum SpritePixel : byte { Clear, Ink, Paper }

/// <summary>A rectangle in sprite pixels, facing right.</summary>
public readonly record struct Box(int X, int Y, int Width, int Height);

public sealed class SpriteFrame(int width, int height)
{
    private readonly SpritePixel[] _pixels = new SpritePixel[width * height];

    public int Width { get; } = width;
    public int Height { get; } = height;

    /// <summary>Where this frame can be hurt.</summary>
    public Box? Hurtbox { get; set; }

    /// <summary>Where this frame deals damage, such as the reach of a sword.</summary>
    public Box? Hitbox { get; set; }

    public SpritePixel this[int x, int y]
    {
        get => _pixels[y * Width + x];
        set => _pixels[y * Width + x] = value;
    }

    /// <summary>Clears the background here, either as drawn or because the outline covers it.</summary>
    public bool IsSolid(int x, int y, bool outline)
    {
        if (this[x, y] != SpritePixel.Clear) return true;
        if (!outline) return false;
        for (var ny = Math.Max(0, y - 1); ny <= Math.Min(Height - 1, y + 1); ny++)
            for (var nx = Math.Max(0, x - 1); nx <= Math.Min(Width - 1, x + 1); nx++)
                if (this[nx, ny] == SpritePixel.Ink) return true;
        return false;
    }

    public SpriteFrame Copy()
    {
        var copy = new SpriteFrame(Width, Height) { Hurtbox = Hurtbox, Hitbox = Hitbox };
        _pixels.CopyTo(copy._pixels, 0);
        return copy;
    }

    /// <summary>The mirror image, boxes included.</summary>
    public SpriteFrame Flipped(bool upsideDown)
    {
        Box? Flip(Box? box) => box is not { } b ? null
            : upsideDown ? b with { Y = Height - b.Y - b.Height } : b with { X = Width - b.X - b.Width };
        var flipped = new SpriteFrame(Width, Height) { Hurtbox = Flip(Hurtbox), Hitbox = Flip(Hitbox) };
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                flipped[upsideDown ? x : Width - 1 - x, upsideDown ? Height - 1 - y : y] = this[x, y];
        return flipped;
    }

    /// <summary>Pixels that leave one side come back on the other. Boxes move too, but stop at the edge.</summary>
    public SpriteFrame Shifted(int right, int down)
    {
        Box? Shift(Box? box) => box is not { } b ? null
            : b with { X = Math.Clamp(b.X + right, 0, Width - b.Width), Y = Math.Clamp(b.Y + down, 0, Height - b.Height) };
        static int Wrap(int at, int size) => (at % size + size) % size;
        var shifted = new SpriteFrame(Width, Height) { Hurtbox = Shift(Hurtbox), Hitbox = Shift(Hitbox) };
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                shifted[Wrap(x + right, Width), Wrap(y + down, Height)] = this[x, y];
        return shifted;
    }

    public bool SameAs(SpriteFrame other) =>
        (Width, Height, Hurtbox, Hitbox) == (other.Width, other.Height, other.Hurtbox, other.Hitbox) && _pixels.AsSpan().SequenceEqual(other._pixels);
}

/// <summary>Shows a frame for a number of game steps (25 per second).</summary>
public readonly record struct AnimationStep(int Frame, int Duration);

public sealed class SpriteAnimation
{
    /// <summary>255 marks the end of an animation in the compiled data.</summary>
    public const int MaxDuration = 250;

    public const string Idle = "idle", Walk = "walk", Slash = "slash", Jump = "jump", Crouch = "crouch", Climb = "climb", Attack = "attack", Fly = "fly";

    /// <summary>The animations the engine plays for each kind of sprite.</summary>
    public static string[] NamesFor(SpriteRole role) => role switch
    {
        SpriteRole.Player => [Idle, Walk, Slash, Jump, Crouch, Climb],
        SpriteRole.Weapon => [Slash],
        SpriteRole.Boss => [Walk, Attack],
        SpriteRole.Shot => [Fly],
        _ => [Walk],
    };

    public string Name { get; set; } = Walk;
    public List<AnimationStep> Steps { get; } = [];
}

public sealed class Sprite
{
    public const int MaxFrames = 32;
    public static readonly (int Width, int Height)[] Sizes = [(16, 16), (16, 24), (24, 24), (24, 8), (24, BossHeight), (16, 8)];

    /// <summary>The engine draws a boss as two 24x24 halves.</summary>
    public const int BossHeight = 48;
    /// <summary>High shots cover this many pixels from the top of a player on the same ground.</summary>
    public const int HighShotClears = 8;

    public Sprite(int width, int height)
    {
        if (!Sizes.Contains((width, height))) throw new InvalidDataException($"Sprites cannot be {width}x{height}.");
        (Width, Height) = (width, height);
    }

    public const int MaxNameLength = 40;
    public string Name { get; set; } = "Sprite";
    public SpriteRole Role { get; set; } = SpriteRole.Enemy;
    public int Width { get; }
    public int Height { get; }

    /// <summary>Adds a one-pixel gap around the ink so the sprite stands out from the scenery.</summary>
    public bool Outline { get; set; } = true;

    /// <summary>Weapon only: position relative to the player, facing right.</summary>
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }

    /// <summary>Can be placed in a level.</summary>
    public bool IsFoe => Role is SpriteRole.Enemy or SpriteRole.Boss;

    // Enemies, bosses and shots.
    public const int MaxHealth = 9, MaxBossHealth = 16, MaxDamage = 8, MaxPoints = 990;
    public int MostHealth => Role == SpriteRole.Boss ? MaxBossHealth : MaxHealth;
    public Behaviour Behaviour { get; set; }
    public int Health { get; set; } = 1;
    public int Damage { get; set; } = 1;
    /// <summary>Score for beating it, in tens.</summary>
    public int Points { get; set; } = 100;

    public List<SpriteFrame> Frames { get; } = [];
    public List<SpriteAnimation> Animations { get; } = [];

    public Sprite Copy()
    {
        var copy = new Sprite(Width, Height)
        {
            Name = Name, Role = Role, Outline = Outline, OffsetX = OffsetX, OffsetY = OffsetY,
            Behaviour = Behaviour, Health = Health, Damage = Damage, Points = Points,
        };
        copy.Frames.AddRange(Frames.Select(f => f.Copy()));
        foreach (var animation in Animations)
        {
            var steps = new SpriteAnimation { Name = animation.Name };
            steps.Steps.AddRange(animation.Steps);
            copy.Animations.Add(steps);
        }
        return copy;
    }
}
