using Studio.Core.Build;
using Studio.Core.Model;

const string usage = """
    studio new <project.json>                    create a project containing the test room
    studio build <project.json> [output folder]  build .tap, .tzx and .sna files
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
