using Studio.Core.Model;

namespace Studio.Core.Build;

public sealed record LevelProblem(string Message, bool StopsBuild = false);

/// <summary>Finds mistakes in how a level is laid out, before it reaches the Spectrum.</summary>
public static class LevelChecker
{
    public static IReadOnlyList<LevelProblem> Check(GameProject project, GameLevel level)
    {
        var problems = new List<LevelProblem>();
        var player = project.Sprites.FirstOrDefault(s => s.Role == SpriteRole.Player);
        if (player is null) return problems; // a room without a player only scrolls

        var (map, tiles) = (level.Map, project.Tiles);
        TileFlags At(int column, int row) =>
            column >= 0 && column < map.Columns && row is >= 0 and < TileMap.Rows ? tiles[map[column, row]].Flags : TileFlags.None;

        var start = level.Start;
        if (start.Column >= map.Columns) problems.Add(new("The player start is outside the map.", true));
        else if (Placement.Y(start, player.Height) < 0) problems.Add(new("The player start is too close to the top.", true));
        else
        {
            if (Enumerable.Range(0, player.Height / 8).Any(r => At(start.Column, start.Row - r).HasFlag(TileFlags.Solid)))
                problems.Add(new("The player starts inside something solid."));
            if (Enumerable.Range(start.Row + 1, TileMap.Rows - start.Row - 1).All(r => (At(start.Column, r) & (TileFlags.Solid | TileFlags.Platform)) == 0))
                problems.Add(new("There is no ground under the player start."));
        }
        var hasExit = Enumerable.Range(0, map.Columns).Any(c => Enumerable.Range(0, TileMap.Rows).Any(r => At(c, r).HasFlag(TileFlags.Exit)));
        if (SpriteCompiler.BossOf(project, level) is not null)
        {
            if (level.Enemies.Count > 1) problems.Add(new("A boss needs the level to itself. Remove the other enemies.", true));
            if (!project.Sprites.Any(s => s.Role == SpriteRole.Shot)) problems.Add(new("A boss needs a Shot sprite to throw. Add one on the Sprites tab.", true));
            if (hasExit) problems.Add(new("The level has an Exit as well as a boss, so the player can leave without a fight."));
            var crouch = player.Animations.Find(a => a.Name == SpriteAnimation.Crouch)?.Steps is { Count: > 0 } steps
                ? steps.Select(s => s.Frame) : [0]; // what is shown without one
            if (crouch.Any(f => SpriteCompiler.Body(player.Frames[f]).Y < Sprite.HighShotClears))
                problems.Add(new($"Crouching does not duck under high shots. The body box of every crouch frame should start at least {Sprite.HighShotClears} pixels down."));
        }
        else if (!hasExit) problems.Add(new("The level has no Exit tile, so it cannot be completed."));

        if (Enumerable.Range(0, TileMap.Rows).Any(r => ((At(0, r) | At(map.Columns - 1, r)) & (TileFlags.Ladder | TileFlags.Rope)) != 0))
            problems.Add(new("Ladders and ropes cannot be in the first or last column.", true));

        var cells = (from r in Enumerable.Range(0, TileMap.Rows) from c in Enumerable.Range(0, map.Columns)
                     where tiles[map[c, r]].IsRemovable select (Column: c, Row: r, Tile: tiles[map[c, r]])).ToList();
        if (cells.Count > 0 && !tiles.Any(LevelCompiler.IsEmpty))
            problems.Add(new("Pickups and crumbling tiles need an empty tile with no behaviour to leave behind.", true));
        if (cells.Any(c => c.Column == map.Columns - 1))
            problems.Add(new("Pickups and crumbling tiles cannot be in the last column.", true));
        foreach (var (name, count, most) in new[]
                 {
                     ("pickups", cells.Count(c => c.Tile.Pickup != Pickup.None), EngineFormat.MaxPickups),
                     ("crumbling tiles", cells.Count(c => c.Tile.Pickup == Pickup.None), EngineFormat.MaxCrumbling),
                 })
            if (count > most) problems.Add(new($"The level has {count} {name}. The most is {most}.", true));
        foreach (var tile in cells.Select(c => c.Tile).Where(t => t.Pickup != Pickup.None && t.Flags.HasFlag(TileFlags.Crumble)).Distinct())
            problems.Add(new($"Tile '{tile.Name}' is both a pickup and a crumbling tile. It can only be one of them.", true));
        // Pickups stay taken after losing a life but crumbled tiles come back, so they cannot share a pair.
        foreach (var c in cells.Where(c => c.Column + 1 < map.Columns && tiles[map[c.Column + 1, c.Row]] is { IsRemovable: true } next
                                           && next.Pickup == Pickup.None != (c.Tile.Pickup == Pickup.None)))
            problems.Add(new($"The pickup and crumbling tile side by side at column {c.Column}, row {c.Row} need a gap.", true));

        if (level.Enemies.Count > EngineFormat.MaxEnemies)
            problems.Add(new($"The level has {level.Enemies.Count} enemies. The most is {EngineFormat.MaxEnemies}.", true));
        foreach (var enemy in level.Enemies)
            if (enemy.At.Column >= map.Columns || Placement.Y(enemy.At, project.Sprites[enemy.Sprite].Height) < 0)
                problems.Add(new($"The enemy at column {enemy.At.Column}, row {enemy.At.Row} does not fit in the map.", true));
        if (FindCrowd(level) is { } crowd)
            problems.Add(new($"More than {EngineFormat.ActiveEnemies} enemies can be awake around column {crowd}. Extra ones will not appear."));
        return problems;
    }

    /// <summary>The first screen position where more enemies are awake than the engine can run.</summary>
    private static int? FindCrowd(GameLevel level)
    {
        var margin = 2 * EngineFormat.WakeMargin / 8;
        for (var left = 0; left <= level.Map.Columns - EngineFormat.WindowColumns; left++)
            if (level.Enemies.Count(e => e.At.Column + e.Right >= left - margin
                                        && e.At.Column - e.Left <= left + EngineFormat.WindowColumns + margin) > EngineFormat.ActiveEnemies)
                return left + EngineFormat.WindowColumns / 2;
        return null;
    }
}
