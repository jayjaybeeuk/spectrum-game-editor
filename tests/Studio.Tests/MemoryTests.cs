using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio.App;
using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;
using Xunit.Abstractions;

namespace Studio.Tests;

/// <summary>The figures for the Spectrum's memory have to be the ones that decide whether a game builds.</summary>
public class MemoryTests(ITestOutputHelper output)
{
    [Fact]
    public void The_figures_are_the_ones_the_build_reports()
    {
        var project = DemoProject.Create();
        project.TitlePicture = new Picture([.. Enumerable.Range(0, Picture.Size).Select(i => (byte)(i * i / 7))]);
        var clock = Stopwatch.StartNew();
        var memory = GameMemory.Measure(project);
        output.WriteLine($"Measured in {clock.ElapsedMilliseconds} ms");
        var folder = Directory.CreateTempSubdirectory("studio-memory").FullName;
        var result = GameBuilder.Build(project, folder);
        Assert.True(result.Success, string.Join('\n', result.Messages));
        Assert.Equal(project.Levels.Count, memory.Levels.Count);
        foreach (var (level, i) in memory.Levels.Select((l, i) => (l, i + 1)))
        {
            Assert.Contains($"Level {i}: Tile pairs: {level.Pairs.Used} of 256", result.Messages);
            Assert.Contains($"Level {i}: Sprites: {level.Sprites.Used:N0} of {EngineFormat.SpriteSpace:N0} bytes", result.Messages);
            Assert.Contains($"Level {i}: Packed: {level.Packed:N0} bytes", result.Messages);
        }
        Assert.Contains($"Effects and 48K music: {memory.Sound.Used:N0} of {memory.Sound.Space:N0} bytes", result.Messages);
        Assert.Contains($"128K music in all: {memory.Music.Used:N0} of {memory.Music.Space:N0} bytes", result.Messages);
        Assert.Contains($"128K memory for levels, music and title picture: {memory.Banks.Used:N0} of {memory.Banks.Space:N0} bytes", result.Messages);
        Assert.Equal(memory.Banks.Used, memory.Levels.Sum(l => l.Packed) + memory.Music.Used + memory.Picture);
        Assert.True(memory.Picture > 0);
    }

    [Fact]
    public void A_level_with_too_many_pairs_is_still_measured()
    {
        var project = GameProject.FromJson(DemoProject.Create().ToJson());
        while (project.Tiles.Count < 40)
            project.Tiles.Add(new Tile { Name = "T", Rows = { [0] = (byte)project.Tiles.Count } });
        var map = project.Levels[1].Map;
        var random = new Random(1);
        for (var r = 0; r < TileMap.Rows; r++)
            for (var c = 0; c < map.Columns; c++) map[c, r] = (byte)random.Next(20, 40);
        var memory = GameMemory.Measure(project);
        Assert.False(memory.Levels[1].Pairs.Fits);
        Assert.Null(memory.Levels[1].Packed);
        Assert.NotNull(memory.Levels[2].Packed);
        Assert.EndsWith("too many", MemoryView.Describe(memory.Levels[1].Pairs, "pairs"));
    }

    [Theory]
    [InlineData(0, 1000, true, 0, false)]
    [InlineData(899, 1000, true, 90, false)]
    [InlineData(900, 1000, true, 90, true)]
    [InlineData(999, 1000, true, 99, true)]
    [InlineData(1000, 1000, true, 100, true)]
    [InlineData(1001, 1000, false, 101, false)]
    public void It_never_looks_full_too_early_or_fitting_too_late(int used, int space, bool fits, int percent, bool nearlyFull)
    {
        var use = new MemoryUse(used, space);
        Assert.Equal((fits, percent, nearlyFull), (use.Fits, use.Percent, use.IsNearlyFull));
    }

    [Fact]
    public Task The_window_follows_edits() => EditorTests.OnWindow(async window =>
    {
        window.Use(new EditorSession(DemoProject.Create()));
        async Task<GameMemory> Next(GameMemory? last)
        {
            var clock = Stopwatch.StartNew();
            while (window.Memory is null || window.Memory == last)
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), "The memory was never measured");
                await Task.Delay(20);
            }
            Dispatcher.UIThread.RunJobs();
            return window.Memory;
        }
        string Text(string name) => window.FindControl<TextBlock>(name)!.Text!;
        string[] Shown() => [.. window.GetVisualDescendants().OfType<MemoryView>().Single().GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")];

        Assert.Equal("128K …", Text("BankText"));
        var first = await Next(null);
        Assert.Equal($"128K {first.Banks.Percent}%", Text("BankText"));
        Assert.Equal($"Sprites {first.Levels[0].Sprites.Percent}%", Text("SpriteText"));
        EditorTests.Screenshot(window, "memory-level.png");
        window.FindControl<Button>("MemoryButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(MemoryView.Describe(first.Levels[2].Sprites, "bytes"), Shown());
        EditorTests.Screenshot(window, "memory.png");

        window.Session.AddLevel(copySelected: true);
        window.Session.Edit(() => window.Session.Level.Name = "ANOTHER");  // while it waits to measure the first
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Measuring…", Shown());
        var second = await Next(first);
        Assert.Equal(first.Levels.Count + 1, second.Levels.Count);
        Assert.Contains("2. ANOTHER", Shown());
        Assert.DoesNotContain("Measuring…", Shown());
        Assert.True(second.Banks.Used > first.Banks.Used);

        window.Session.Undo();
        window.Session.Undo();
        var third = await Next(second);
        Assert.Equal(first.Banks, third.Banks);
        Assert.DoesNotContain("2. ANOTHER", Shown());
    });
}
