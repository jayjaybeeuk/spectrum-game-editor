using Avalonia;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args) => args is ["--build", var project, var folder]
        ? Build(project, folder)
        : BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    /// <summary>Builds a game without opening the window. A Windows app has no console, so what happened goes in build.log.</summary>
    public static int Build(string project, string folder)
    {
        Directory.CreateDirectory(folder);
        var log = Path.Combine(folder, "build.log");
        try
        {
            var result = GameBuilder.Build(GameProject.Load(project), folder);
            File.WriteAllLines(log, result.Messages);
            return result.Success ? 0 : 1;
        }
        catch (Exception e)
        {
            File.WriteAllText(log, e.ToString());
            return 2;
        }
    }
}
