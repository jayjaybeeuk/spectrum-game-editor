namespace Studio.Core.Model;

/// <summary>A cell that something stands in: its feet are on the bottom edge.</summary>
public readonly record struct Cell(int Column, int Row);

/// <summary>An enemy and how many cells it patrols to each side.</summary>
public sealed record EnemySpawn(int Sprite, Cell At, int Left, int Right);

/// <summary>One level of a game. Tiles, blocks and sprites belong to the project, so every level can use them.</summary>
public sealed class GameLevel
{
    public const int MaxNameLength = 28;
    /// <summary>Shown under the game as the level starts. If blank, the game's title is.</summary>
    public string Name { get; set; } = "";
    public TileMap Map { get; set; } = new(64);
    public Cell Start { get; set; } = new(3, 10);
    public List<EnemySpawn> Enemies { get; } = [];
    public Tune? Tune { get; set; }

    public GameLevel Copy()
    {
        var copy = new GameLevel { Name = Name, Map = new TileMap(Map.Columns), Start = Start, Tune = Tune };
        for (var r = 0; r < TileMap.Rows; r++)
            for (var c = 0; c < Map.Columns; c++) copy.Map[c, r] = Map[c, r];
        copy.Enemies.AddRange(Enemies);
        return copy;
    }
}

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
