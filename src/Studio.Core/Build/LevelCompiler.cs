using Studio.Core.Model;

namespace Studio.Core.Build;

/// <summary>A pair of neighbouring cells whose colours cannot scroll past each other cleanly.</summary>
public sealed record ColourClash(int Column, int Row, string Reason);

/// <summary>What a tile pair becomes when the game takes away one of its tiles.</summary>
public sealed record PairChange(byte From, byte To, Pickup Pickup);

public sealed record CompiledLevel(
    byte[] Pairs, byte[] Attributes, byte[] Flags, byte[] Map,
    int PairCount, IReadOnlyList<ColourClash> Clashes,
    IReadOnlyList<PairChange> LeftRemoved, IReadOnlyList<PairChange> RightRemoved, int CrumbleCells, int PickupCells)
{
    public bool FitsPairBudget => PairCount <= EngineFormat.MaxPairs;

    /// <summary>As they sit in memory: pairs, colours, behaviour.</summary>
    public byte[] Tiles => [.. Pairs, .. Attributes, .. Flags];
}

/// <summary>
/// Turns the map into left/right tile pairs, pre-shifted to every scroll offset. At a non-zero
/// offset each screen byte shows part of two tiles, so drawing a pair is a plain table lookup.
/// </summary>
public static class LevelCompiler
{
    public static CompiledLevel Compile(GameProject project, GameLevel level)
    {
        var map = level.Map;
        var pairs = new byte[EngineFormat.PairTableSize];
        var attributes = new byte[EngineFormat.MaxPairs];
        var flags = new byte[EngineFormat.MaxPairs];
        // One 256-byte page per map row, so the engine can index a column with L alone.
        var output = new byte[TileMap.Rows * EngineFormat.MaxMapColumns];
        var known = new Dictionary<string, int>();
        var clashes = new List<ColourClash>();

        var blank = project.Tiles.FirstOrDefault(IsEmpty);
        var (leftRemoved, rightRemoved) = (new Dictionary<int, PairChange>(), new Dictionary<int, PairChange>());
        var (crumbleCells, pickupCells) = (0, 0);

        for (var row = 0; row < TileMap.Rows; row++)
            for (var column = 0; column < map.Columns; column++)
            {
                var left = project.Tiles[map[column, row]];
                var right = column + 1 < map.Columns ? project.Tiles[map[column + 1, row]] : left;
                if (FindClash(left, right) is { } reason) clashes.Add(new ColourClash(column, row, reason));
                output[row * EngineFormat.MaxMapColumns + column] = (byte)Pair(left, right);

                if (left.Pickup != Pickup.None) pickupCells++;
                else if (left.IsRemovable) crumbleCells++;
                if (blank is null) continue;
                // Either tile may go first, so every order needs its pairs.
                foreach (var l in left.IsRemovable ? new[] { left, blank } : [left])
                    foreach (var r in right.IsRemovable ? new[] { right, blank } : [right])
                    {
                        var from = Pair(l, r);
                        if (l.IsRemovable) leftRemoved.TryAdd(from, new PairChange((byte)from, (byte)Pair(blank, r), l.Pickup));
                        if (r.IsRemovable) rightRemoved.TryAdd(from, new PairChange((byte)from, (byte)Pair(l, blank), Pickup.None));
                    }
            }

        return new CompiledLevel(pairs, attributes, flags, output, known.Count, clashes,
            [.. leftRemoved.Values], [.. rightRemoved.Values], crumbleCells, pickupCells);

        int Pair(Tile left, Tile right)
        {
            // Pairs that would compile to the same bytes share one entry. Where a tile can be removed,
            // what is left behind has to be the same too, so the hidden colours count.
            var attribute = PairAttribute(left, right);
            var hidden = left.IsRemovable ? right.Attribute.Value : (byte)0;
            var key = Convert.ToHexString([.. left.Rows, .. right.Rows, attribute.Value, FlagByte(left),
                (byte)left.Pickup, hidden, (byte)(right.IsRemovable ? 1 : 0)]);
            if (known.TryGetValue(key, out var index)) return index;
            index = known.Count;
            known.Add(key, index);
            if (index < EngineFormat.MaxPairs)
            {
                WritePair(pairs, index, left, right);
                attributes[index] = attribute.Value;
                flags[index] = FlagByte(left);
            }
            return index;
        }
    }

    /// <summary>The tile that shows where another has been removed.</summary>
    public static bool IsEmpty(Tile tile) => tile is { IsBlank: true, Flags: TileFlags.None, Pickup: Pickup.None };

    private static byte FlagByte(Tile tile) => (byte)((int)tile.Flags
        | (tile.Flags.HasFlag(TileFlags.Crumble) ? (int)TileFlags.Platform : 0)
        | (tile.Pickup != Pickup.None ? EngineFormat.PickupFlag : 0));

    /// <summary>
    /// A blank cell takes its right-hand neighbour's colours, so a coloured shape can slide
    /// into it without changing colour. This only looks right when <see cref="FindClash"/> is null.
    /// </summary>
    public static ZxAttribute PairAttribute(Tile left, Tile right) =>
        left.IsBlank ? right.Attribute : left.Attribute;

    public static string? FindClash(Tile left, Tile right)
    {
        if (left.Attribute.PaperRgb != right.Attribute.PaperRgb)
            return $"'{left.Name}' and '{right.Name}' have different paper colours";
        if (!left.IsBlank && !right.IsBlank && left.Attribute.InkRgb != right.Attribute.InkRgb)
            return $"'{left.Name}' and '{right.Name}' have different ink colours with no blank cell between them";
        return null;
    }

    private static void WritePair(byte[] pairs, int index, Tile left, Tile right)
    {
        for (var shift = 0; shift < EngineFormat.Shifts; shift++)
        {
            var pixels = shift * EngineFormat.PixelsPerShift;
            for (var line = 0; line < Tile.Size; line++)
                pairs[(shift * 8 + line) * 256 + index] =
                    (byte)(((left.Rows[line] << 8) | right.Rows[line]) >> (8 - pixels));
        }
    }
}
