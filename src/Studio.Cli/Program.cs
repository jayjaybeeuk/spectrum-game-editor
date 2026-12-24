using Studio.Core.Build;
using Studio.Core.Model;

const string usage = """
    studio new <project.json>                    create a project containing the test room
    studio build <project.json> [output folder]  build .tap, .tzx and .sna files
    studio tune <project.json> title|level <file.ym or file.psg>  use a tune
    """;

try
{
    switch (args)
    {
        case ["new", var path]:
            if (File.Exists(path)) return Fail($"{path} already exists.");
            DemoProject.Create().Save(path);
            Console.WriteLine($"Created {path}");
            return 0;
        case ["build", var path, .. var rest] when rest.Length <= 1:
            var folder = rest.Length == 1 ? rest[0] : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "build");
            var result = GameBuilder.Build(GameProject.Load(path), folder);
            foreach (var message in result.Messages) Console.WriteLine(message);
            return result.Success ? 0 : 1;
        case ["tune", var path, "title" or "level", var file]:
            var project = GameProject.Load(path);
            var tune = TuneImporter.Import(file);
            if (args[2] == "title") project.TitleTune = tune;
            else project.LevelTune = tune;
            var sound = SoundCompiler.Compile(project);
            foreach (var message in sound.Messages) Console.WriteLine(message);
            if (sound.Problem is { } problem) return Fail(problem);
            project.Save(path);
            Console.WriteLine($"{tune.Name}: {tune.Seconds:0} seconds, repeating from {tune.LoopFrame / (double)Tune.FramesPerSecond:0.0}");
            return 0;
        default:
            return Fail(usage);
    }
}
catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException or ArgumentException or UnauthorizedAccessException)
{
    return Fail(e.Message);
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
