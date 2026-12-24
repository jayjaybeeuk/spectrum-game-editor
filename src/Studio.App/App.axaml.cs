using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Studio.App;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(InitialProject(desktop.Args));
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>macOS can pass its own options, such as -psn_0_12345, when an app is opened from Finder.</summary>
    public static string? InitialProject(IReadOnlyList<string>? args)
    {
        for (var i = 0; i < (args?.Count ?? 0); i++)
        {
            if (!args![i].StartsWith('-')) return args[i];
            if (!args[i].StartsWith("-psn_", StringComparison.Ordinal)) i++; // Cocoa options come in -Name Value pairs
        }
        return null;
    }
}
