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
}

public sealed class Tile
{
    public const int Size = 8;

    public string Name { get; set; } = "Tile";
    public byte[] Rows { get; } = new byte[Size];
    public ZxAttribute Attribute { get; set; } = new(7, 0, false);
    public TileFlags Flags { get; set; }

    public bool IsBlank => Rows.All(row => row == 0);

    public bool this[int x, int y]
    {
        get => (Rows[y] & (0x80 >> x)) != 0;
        set => Rows[y] = (byte)(value ? Rows[y] | (0x80 >> x) : Rows[y] & ~(0x80 >> x));
    }
}
