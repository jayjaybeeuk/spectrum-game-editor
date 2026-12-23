namespace Studio.Core.Model;

/// <summary>A cell that something stands in: its feet are on the bottom edge.</summary>
public readonly record struct Cell(int Column, int Row);

/// <summary>An enemy and how many cells it patrols to each side.</summary>
public sealed record EnemySpawn(int Sprite, Cell At, int Left, int Right);

/// <summary>A named 16x16 stamp of four tiles: top left, top right, bottom left, bottom right.</summary>
public sealed class Block
{
    public const int Size = 2;
    public string Name { get; set; } = "Block";
    public byte[] Tiles { get; } = new byte[Size * Size];
}

public static class Placement
{
    /// <summary>Left edge in pixels of a sprite centred on a cell. Always even, as the engine needs.</summary>
    public static int X(Cell cell, int width) => cell.Column * Tile.Size + Tile.Size / 2 - width / 2;

    public static int Y(Cell cell, int height) => (cell.Row + 1) * Tile.Size - height;
}
