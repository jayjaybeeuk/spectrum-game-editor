namespace Studio.Core.Build;

/// <summary>Somewhere in a 128K's spare memory. The address is where it appears when its bank is paged in.</summary>
public readonly record struct BankPlace(int Bank, int Address);

/// <summary>Shares out the memory banks a 128K has and a 48K does not: 1, 3, 4, 6 and 7.</summary>
public sealed class BankPacker
{
    /// <summary>
    /// Music is read during play, so it must be in a bank that the screen does not slow on a 128K or +2: 4 or 6.
    /// Levels are only read between levels, so they fill the slow banks first.
    /// </summary>
    public static readonly int[] MusicBanks = [4, 6], LevelBanks = [1, 3, 7, 4, 6];

    private readonly Dictionary<int, int> _used = LevelBanks.ToDictionary(b => b, _ => 0);

    public int Used => _used.Values.Sum();
    public static int Space => LevelBanks.Length * EngineFormat.BankSize;

    /// <summary>Places the largest first, which leaves the least waste. Returns null if they do not all fit.</summary>
    public BankPlace[]? Place(IReadOnlyList<int> sizes, IReadOnlyList<int> banks)
    {
        var places = new BankPlace[sizes.Count];
        foreach (var i in Enumerable.Range(0, sizes.Count).OrderByDescending(i => sizes[i]))
        {
            var bank = banks.Cast<int?>().FirstOrDefault(b => _used[b!.Value] + sizes[i] <= EngineFormat.BankSize);
            if (bank is not { } found) return null;
            places[i] = new BankPlace(found, EngineFormat.BankAddress + _used[found]);
            _used[found] += sizes[i];
        }
        return places;
    }
}
