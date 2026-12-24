namespace Studio.Core.Model;

[Flags]
public enum TileFlags : byte
{
    None = 0,
    Solid = 1,
    Platform = 2,
    Ladder = 4,
    Hazard = 8,
    Rope = 16,
    /// <summary>Touching this completes the level.</summary>
    Exit = 32,
    /// <summary>A platform that vanishes shortly after it is stepped on.</summary>
    Crumble = 64,
}

/// <summary>What the player gets by touching a tile, which then vanishes.</summary>
public enum Pickup { None, Treasure, Potion, Armour, Weapon, Life }

public sealed class Tile
{
    public const int Size = 8;

    public string Name { get; set; } = "Tile";
    public byte[] Rows { get; } = new byte[Size];
    public ZxAttribute Attribute { get; set; } = new(7, 0, false);
    public TileFlags Flags { get; set; }
    public Pickup Pickup { get; set; }

    /// <summary>The game can take this tile off the map.</summary>
    public bool IsRemovable => Pickup != Pickup.None || Flags.HasFlag(TileFlags.Crumble);

    public bool IsBlank => Rows.All(row => row == 0);

    public bool this[int x, int y]
    {
        get => (Rows[y] & (0x80 >> x)) != 0;
        set => Rows[y] = (byte)(value ? Rows[y] | (0x80 >> x) : Rows[y] & ~(0x80 >> x));
    }
}
