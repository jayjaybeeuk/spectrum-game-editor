using Studio.Core.Build;
using Studio.Core.Model;

const string usage = """
    studio new <project.json>                    create a project containing the test room
    studio build <project.json> [output folder] [first level]   build .tap, .tzx and .sna files
    studio tune <project.json> title|<level number> <file.ym or file.psg>   use a tune
    studio picture <project.json> <file.scr>|none   fill the title screen with a picture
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
        case ["build", var path, .. var rest] when rest.Length <= 2 && (rest.Length < 2 || int.TryParse(rest[1], out _)):
            var folder = rest.Length >= 1 ? rest[0] : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "build");
            var result = GameBuilder.Build(GameProject.Load(path), folder, firstLevel: rest.Length == 2 ? int.Parse(rest[1]) - 1 : 0);
            foreach (var message in result.Messages) Console.WriteLine(message);
            return result.Success ? 0 : 1;
        case ["tune", var path, var where, var file] when where == "title" || int.TryParse(where, out _):
            var project = GameProject.Load(path);
            if (where != "title" && (int.Parse(where) < 1 || int.Parse(where) > project.Levels.Count)) return Fail($"There is no level {where}.");
            var tune = TuneImporter.Import(file);
            if (where == "title") project.TitleTune = tune;
            else project.Levels[int.Parse(where) - 1].Tune = tune;
            var sound = SoundCompiler.Compile(project);
            foreach (var message in sound.Messages) Console.WriteLine(message);
            if (sound.Problem is { } problem) return Fail(problem);
            project.Save(path);
            Console.WriteLine($"{tune.Name}: {tune.Seconds:0} seconds, repeating from {tune.LoopFrame / (double)Tune.FramesPerSecond:0.0}");
            return 0;
        case ["picture", var path, var file]:
            var pictured = GameProject.Load(path);
            pictured.TitlePicture = file == "none" ? null : new Picture(File.ReadAllBytes(file));
            if (pictured.TitlePicture is { } picture) Console.WriteLine(PictureCompiler.Compile(picture, SoundCompiler.Compile(pictured)).Message);
            pictured.Save(path);
            return 0;
        default:
            return Fail(usage);
    }
}
catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException or ArgumentException or FormatException or UnauthorizedAccessException)
{
    return Fail(e.Message);
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
