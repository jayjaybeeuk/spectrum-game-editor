using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio.App;
using Studio.Core.Model;

namespace Studio.Tests;

/// <summary>The studio on screens smaller than it would like.</summary>
public class WindowTests
{
    [Theory] // what each screen has left above the Windows taskbar
    [InlineData(1920, 1032, 1280, 820, 9)]  // a desktop monitor: room to spare
    [InlineData(1366, 720, 1280, 680, 9)]   // a small laptop
    [InlineData(1280, 672, 1264, 632, 9)]   // a 1920x1080 laptop at 150%
    [InlineData(1024, 720, 1008, 680, 7)]
    [InlineData(640, 480, 1000, 620, 4)]     // too small to be usable: no smaller than the least
    public Task The_window_fits_the_screen_and_shows_every_control(double width, double height, double expectedWidth, double expectedHeight, int leastRows) =>
        EditorTests.OnWindow(window =>
        {
            window.FitTo(new Size(width, height));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(new Size(expectedWidth, expectedHeight), window.ClientSize);
            var tabs = window.FindControl<TabControl>("Tabs")!;
            foreach (var tool in new[] { "TilesTool", "EnemiesTool" })
            {
                window.FindControl<RadioButton>(tool)!.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                AllInside(window);
                var map = window.FindControl<Control>("Map")!.FindAncestorOfType<ScrollViewer>()!;
                var rows = map.Bounds.Height / (Tile.Size * window.FindControl<MapCanvas>("Map")!.Zoom);
                Assert.True(rows >= leastRows, $"Only {rows:0.0} of the map's {TileMap.Rows} rows show");
                EditorTests.Screenshot(window, $"window-{expectedWidth}x{expectedHeight}-{tool}.png");
            }
            for (tabs.SelectedIndex = 1; ; tabs.SelectedIndex++)
            {
                Dispatcher.UIThread.RunJobs();
                AllInside(window);
                EditorTests.Screenshot(window, $"window-{expectedWidth}x{expectedHeight}-tab{tabs.SelectedIndex}.png");
                if (tabs.SelectedIndex == tabs.ItemCount - 1) break;
            }
            return Task.CompletedTask;
        });

    /// <summary>Every control can be reached: it is in the window, or in something that scrolls.</summary>
    private static void AllInside(Window window)
    {
        foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Name is not null && c.TemplatedParent is null))
        {
            if (control.FindAncestorOfType<ScrollViewer>() is { TemplatedParent: null }) continue;
            var corner = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), window)!.Value;
            Assert.True(corner.X <= window.ClientSize.Width + 0.5 && corner.Y <= window.ClientSize.Height + 0.5,
                $"{control.Name} ends at {corner}, outside {window.ClientSize}");
        }
    }
}
