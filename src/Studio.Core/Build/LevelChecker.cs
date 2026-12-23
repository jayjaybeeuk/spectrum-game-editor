using Studio.Core.Model;

namespace Studio.Core.Build;

public sealed record LevelProblem(string Message, bool StopsBuild = false);

/// <summary>Finds mistakes in how a level is laid out, before it reaches the Spectrum.</summary>
public static class LevelChecker
{
    public static IReadOnlyList<LevelProblem> Check(GameProject project)
    {
        var problems = new List<LevelProblem>();
        var player = project.Sprites.FirstOrDefault(s => s.Role == SpriteRole.Player);
        if (player is null) return problems; // a room without a player only scrolls

        var (map, tiles) = (project.Map, project.Tiles);
        TileFlags At(int column, int row) =>
            column >= 0 && column < map.Columns && row is >= 0 and < TileMap.Rows ? tiles[map[column, row]].Flags : TileFlags.None;

        var start = project.Start;
        if (start.Column >= map.Columns) problems.Add(new("The player start is outside the map.", true));
        else if (Placement.Y(start, player.Height) < 0) problems.Add(new("The player start is too close to the top.", true));
        else
        {
            if (Enumerable.Range(0, player.Height / 8).Any(r => At(start.Column, start.Row - r).HasFlag(TileFlags.Solid)))
                problems.Add(new("The player starts inside something solid."));
            if (Enumerable.Range(start.Row + 1, TileMap.Rows - start.Row - 1).All(r => (At(start.Column, r) & (TileFlags.Solid | TileFlags.Platform)) == 0))
                problems.Add(new("There is no ground under the player start."));
        }
        if (!Enumerable.Range(0, map.Columns).Any(c => Enumerable.Range(0, TileMap.Rows).Any(r => At(c, r).HasFlag(TileFlags.Exit))))
            problems.Add(new("The level has no Exit tile, so it cannot be completed."));

        if (Enumerable.Range(0, TileMap.Rows).Any(r => ((At(0, r) | At(map.Columns - 1, r)) & (TileFlags.Ladder | TileFlags.Rope)) != 0))
            problems.Add(new("Ladders and ropes cannot be in the first or last column.", true));

        if (project.Enemies.Count > EngineFormat.MaxEnemies)
            problems.Add(new($"The level has {project.Enemies.Count} enemies. The most is {EngineFormat.MaxEnemies}.", true));
        foreach (var enemy in project.Enemies)
            if (enemy.At.Column >= map.Columns || Placement.Y(enemy.At, project.Sprites[enemy.Sprite].Height) < 0)
                problems.Add(new($"The enemy at column {enemy.At.Column}, row {enemy.At.Row} does not fit in the map.", true));
        if (FindCrowd(project) is { } crowd)
            problems.Add(new($"More than {EngineFormat.ActiveEnemies} enemies can be awake around column {crowd}. Extra ones will not appear."));
        return problems;
    }

    /// <summary>The first screen position where more enemies are awake than the engine can run.</summary>
    private static int? FindCrowd(GameProject project)
    {
        var margin = 2 * EngineFormat.WakeMargin / 8;
        for (var left = 0; left <= project.Map.Columns - EngineFormat.WindowColumns; left++)
            if (project.Enemies.Count(e => e.At.Column + e.Right >= left - margin
                                        && e.At.Column - e.Left <= left + EngineFormat.WindowColumns + margin) > EngineFormat.ActiveEnemies)
                return left + EngineFormat.WindowColumns / 2;
        return null;
    }
}
