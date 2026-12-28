using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio.Core.Build;

namespace Studio.App;

/// <summary>What the game takes of the Spectrum's memory, level by level.</summary>
public partial class MemoryView : UserControl
{
    private static readonly IBrush Warning = Brushes.Orange, Full = Brushes.OrangeRed;

    private GameMemory? _shown;

    public MemoryView() => InitializeComponent();

    /// <summary>Fills a meter, and gives it its usual colour, or another when there is little or no room left.</summary>
    public static void Fill(ProgressBar meter, MemoryUse use)
    {
        meter.Maximum = 1;
        meter.Value = Math.Min(1, use.Share);
        if (!use.Fits) meter.Foreground = Full;
        else if (use.IsNearlyFull) meter.Foreground = Warning;
        else meter.ClearValue(ForegroundProperty);
    }

    /// <summary>In words too, because colour alone does not tell everyone.</summary>
    public static string Describe(MemoryUse use, string unit) => $"{use.Used:N0} of {use.Space:N0} {unit}"
        + (use.Used > use.Space ? $" - {use.Used - use.Space:N0} too many" : !use.Fits ? " - does not fit" : use.IsNearlyFull ? " - nearly full" : "");

    /// <param name="memory">Null until it has been measured.</param>
    /// <param name="upToDate">False while a change is being measured.</param>
    public void Show(GameMemory? memory, bool upToDate)
    {
        StatusText.Text = upToDate ? "" : "Measuring…";
        if (memory is null || memory == _shown) return; // the last figures stay until there are new ones
        _shown = memory;
        LevelRows.Children.Clear();
        LevelRows.RowDefinitions.Clear();
        AddRow(LevelRows, Heading("Level"), Heading("Tile pairs"), Heading("Sprites"), Heading("Packed"));
        foreach (var level in memory.Levels)
            AddRow(LevelRows, Words(level.Name), Meter(level.Pairs, "pairs"), Meter(level.Sprites, "bytes"),
                Words(level.Packed is { } packed ? $"{packed:N0} bytes" : "Too many pairs"));

        GameRows.Children.Clear();
        GameRows.RowDefinitions.Clear();
        var (levels, music) = (memory.Levels.Sum(l => l.Packed ?? 0), memory.Music.Used);
        AddRow(GameRows, Words("Sound effects and 48K title music"), Meter(memory.Sound, "bytes"), Note("In memory all the time, on every Spectrum."));
        AddRow(GameRows, Words("128K music"), Meter(memory.Music, "bytes"), Note("A 128K can play music from two of its extra banks."));
        AddRow(GameRows, Words("All of the 128K's extra banks"), Meter(memory.Banks, "bytes"),
            Note($"Levels {levels:N0}, music {music:N0}, title picture {memory.Picture:N0}. A 48K loads each level from tape instead."));
    }

    private static void AddRow(Grid grid, params Control[] cells)
    {
        grid.RowDefinitions.Add(new(GridLength.Auto));
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetRow(cells[i], grid.RowDefinitions.Count - 1);
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
    }

    private static TextBlock Words(string text) => new() { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 12, Opacity = 0.6 };

    private static TextBlock Note(string text) => new() { Text = text, FontSize = 12, Opacity = 0.6, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static StackPanel Meter(MemoryUse use, string unit)
    {
        var bar = new ProgressBar { MinWidth = 0, Height = 6, CornerRadius = new CornerRadius(3) };
        Fill(bar, use);
        return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = Describe(use, unit), FontSize = 13 }, bar } };
    }
}
