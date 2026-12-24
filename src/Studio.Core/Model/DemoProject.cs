using System.Reflection;

namespace Studio.Core.Model;

/// <summary>The demo game. It is samples/test-room.json, built in.</summary>
public static class DemoProject
{
    public static GameProject Create()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("demo.json")
            ?? throw new InvalidOperationException("The demo project is missing from Studio.Core.");
        using var reader = new StreamReader(stream);
        return GameProject.FromJson(reader.ReadToEnd());
    }

    /// <summary>The demo's tiles, blocks and sprites with an empty map, for a new game.</summary>
    public static GameProject CreateEmpty()
    {
        var project = Create();
        project.Name = "NEW GAME";
        project.Levels.Clear();
        project.Levels.Add(new GameLevel { Name = "LEVEL 1" });
        return project;
    }
}
