using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Studio.App;
using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.Tests;

public class PictureTests
{
    private const uint White = 0xFFFFFFFF, Black = 0xFF000000, Blue = 0xFF0000D7, Yellow = 0xFFFFFF00;

    private static string Temporary() => Directory.CreateTempSubdirectory("studio").FullName;

    /// <summary>Random pixels and colours, without FLASH.</summary>
    private static Picture Noise(int seed = 1, int pixelBytes = Picture.PixelBytes)
    {
        var (random, screen) = (new Random(seed), new byte[Picture.Size]);
        random.NextBytes(screen.AsSpan(0, pixelBytes));
        for (var i = Picture.PixelBytes; i < Picture.Size; i++) screen[i] = (byte)random.Next(128);
        return new Picture(screen);
    }

    private static uint[] Pixels(int width, int height, Func<int, int, uint> pixel) =>
        [.. Enumerable.Range(0, width * height).Select(i => pixel(i % width, i / width))];

    private static uint[] Pixels(Picture picture) => Pixels(Picture.Width, Picture.Height, (x, y) => picture[x, y]);

    [Fact]
    public void The_screen_is_laid_out_as_the_Spectrum_has_it()
    {
        var screen = new byte[Picture.Size];
        screen[0x0100] = 0x80;                          // the second line down
        screen[0x0020 + 31] = 0x01;                     // the second row's last pixel
        screen[0x1000 + 0x07E0] = 0x80;                 // the last line
        Array.Fill(screen, (byte)0x4E, Picture.PixelBytes, Picture.Columns * Picture.Rows); // bright yellow on blue
        var picture = new Picture(screen);
        var lit = Pixels(picture).Select((p, i) => (p, At: (i % Picture.Width, i / Picture.Width))).Where(p => p.p == Yellow).Select(p => p.At);
        Assert.Equal([(0, 1), (255, 8), (0, 191)], lit);
        Assert.Equal(0xFF0000FF, picture[5, 5]);
        Assert.Throws<InvalidDataException>(() => new Picture(new byte[Picture.Size - 1]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_image_already_in_the_Spectrums_colours_is_not_changed(bool dots)
    {
        var picture = Noise();
        var pixels = Pixels(picture);
        Assert.Equal(pixels, Pixels(PictureConverter.Convert(pixels, Picture.Width, Picture.Height, dots: dots)));
        // Nor is one that was enlarged
        var large = Pixels(Picture.Width * 3, Picture.Height * 3, (x, y) => picture[x / 3, y / 3]);
        Assert.Equal(pixels, Pixels(PictureConverter.Convert(large, Picture.Width * 3, Picture.Height * 3, dots: dots)));
    }

    [Fact]
    public void Shades_become_dots_only_if_asked()
    {
        var between = Pixels(Picture.Width, Picture.Height, (_, _) => 0xFF00006B); // half way from black to blue
        var mixed = Pixels(PictureConverter.Convert(between, Picture.Width, Picture.Height));
        Assert.Equal([Black, Blue], mixed.Distinct().Order());
        Assert.InRange(mixed.Count(p => p == Blue) / (double)mixed.Length, 0.4, 0.6);
        Assert.Single(Pixels(PictureConverter.Convert(between, Picture.Width, Picture.Height, dots: false)).Distinct());
    }

    [Fact]
    public void Wide_and_tall_images_are_cropped_or_shown_whole()
    {
        // White with yellow ends, twice as wide as the screen and then twice as tall
        var wide = Pixels(512, 192, (x, _) => x is < 128 or >= 384 ? Yellow : White);
        Assert.All(Pixels(PictureConverter.Convert(wide, 512, 192)), p => Assert.Equal(White, p));
        var whole = PictureConverter.Convert(wide, 512, 192, crop: false);
        Assert.Equal((Black, Yellow, White, Yellow, Black), (whole[128, 47], whole[10, 96], whole[128, 96], whole[250, 96], whole[128, 144]));
        var tall = Pixels(256, 384, (_, y) => y is < 96 or >= 288 ? Yellow : White);
        Assert.All(Pixels(PictureConverter.Convert(tall, 256, 384)), p => Assert.Equal(White, p));
        whole = PictureConverter.Convert(tall, 256, 384, crop: false);
        Assert.Equal((Black, Yellow, White, Black), (whole[63, 96], whole[128, 10], whole[128, 96], whole[192, 96]));
        Assert.All(Pixels(PictureConverter.Convert([0x00FFFFFF], 1, 1)), p => Assert.Equal(Black, p)); // see-through, and tiny
    }

    [Fact]
    public void The_picture_is_saved_with_the_project()
    {
        var project = DemoProject.Create();
        Assert.Null(project.TitlePicture);              // as in every project from before there were any
        Assert.True(project.TitlePictureMessage);
        (project.TitlePicture, project.TitlePictureMessage) = (Noise(), false);
        var again = GameProject.FromJson(project.ToJson());
        Assert.True(again.TitlePicture!.Matches(project.TitlePicture));
        Assert.False(again.TitlePictureMessage);
        Assert.Equal(project.ToJson(), again.ToJson());
    }

    [Theory]
    [InlineData(500, true)]
    [InlineData(4500, false)]
    public void The_build_says_whether_a_48K_can_keep_the_picture(int pixelBytes, bool kept)
    {
        var project = DemoProject.Create();
        var without = GameBuilder.Build(project, Temporary());
        project.TitlePicture = Noise(pixelBytes: pixelBytes);
        var result = GameBuilder.Build(project, Temporary());
        Assert.True(result.Success, string.Join('\n', result.Messages));
        Assert.Contains(result.Messages, m => m.StartsWith("Title picture:") && m.Contains("until the first game") != kept);
        Assert.DoesNotContain(without.Messages, m => m.StartsWith("Title picture:"));
        Assert.DoesNotContain("picture.zx0", Directory.GetFiles(without.OutputFolder).Select(Path.GetFileName));

        // A 48K's snapshot has the packed picture to keep, or else shows it once, less two bytes that the snapshot needs there.
        var memory = File.ReadAllBytes(result.SnaPath)[27..];
        var packed = memory.AsSpan().IndexOf(File.ReadAllBytes(Path.Combine(result.OutputFolder, "picture.zx0")));
        Assert.Equal(kept, packed >= 0);
        Assert.Equal(!kept, memory.AsSpan(2, Picture.Size - 2).SequenceEqual(project.TitlePicture.Screen[2..]));
    }

    [Fact]
    public Task Pictures_are_imported_converted_and_removed() => EditorTests.OnWindow(async window =>
    {
        window.FindControl<TabControl>("Tabs")!.SelectedIndex = 3;
        Dispatcher.UIThread.RunJobs();
        var (view, session, folder) = (window.FindControl<PictureView>("TitlePicture")!, window.Session, Temporary());
        T Control<T>(string name) where T : Control => view.FindControl<T>(name)!;
        var before = session.Project.ToJson();
        EditorTests.Screenshot(window, "title-none.png");
        Assert.False(Control<Button>("RemoveButton").IsEnabled);

        // A sunset over hills, with shades that need dots, and wider than the screen
        const int width = 800, height = 480;
        var path = Path.Combine(folder, "sunset.png");
        using (var bitmap = new WriteableBitmap(new(width, height), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque))
        {
            using (var buffer = bitmap.Lock())
                for (var y = 0; y < height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(Enumerable.Range(0, width).Select(x => unchecked((int)Sunset(x, y))).ToArray(), 0, buffer.Address + y * buffer.RowBytes, width);
            using var file = File.Create(path);
            bitmap.Save(file, new PngBitmapEncoderOptions());
        }
        view.Import(path);
        var expected = PictureConverter.Convert(Pixels(width, height, Sunset), width, height);
        Assert.True(expected.Matches(session.Project.TitlePicture));
        for (var i = 0; i < 200 && string.IsNullOrEmpty(Control<TextBlock>("SizeText").Text); i++) await Task.Delay(50);
        Assert.StartsWith("Title picture:", Control<TextBlock>("SizeText").Text);
        Dispatcher.UIThread.RunJobs();
        EditorTests.Screenshot(window, "title-picture.png");

        // The choices convert the same image again, each as one undo step
        Control<CheckBox>("DotsBox").IsChecked = false;
        Assert.True(PictureConverter.Convert(Pixels(width, height, Sunset), width, height, dots: false).Matches(session.Project.TitlePicture));
        Control<CheckBox>("CropBox").IsChecked = false;
        Assert.True(PictureConverter.Convert(Pixels(width, height, Sunset), width, height, crop: false, dots: false).Matches(session.Project.TitlePicture));
        session.Undo();
        session.Undo();
        Assert.True(expected.Matches(session.Project.TitlePicture));
        Control<CheckBox>("MessageBox").IsChecked = false;
        Assert.False(session.Project.TitlePictureMessage);
        Dispatcher.UIThread.RunJobs();
        EditorTests.Screenshot(window, "title-no-message.png");

        // A Spectrum screen is used as it is, and the choices leave it alone
        var screen = Noise(3);
        path = Path.Combine(folder, "noise.SCR");
        File.WriteAllBytes(path, screen.Screen.ToArray());
        view.Import(path);
        Control<CheckBox>("DotsBox").IsChecked = true;
        Assert.True(screen.Matches(session.Project.TitlePicture));

        foreach (var (name, content) in new[] { ("short.scr", new byte[100]), ("bad.png", new byte[100]) })
        {
            File.WriteAllBytes(Path.Combine(folder, name), content);
            view.Import(Path.Combine(folder, name));
            Assert.Contains($"Could not import {Path.Combine(folder, name)}", window.FindControl<TextBox>("Log")!.Text);
            Assert.True(screen.Matches(session.Project.TitlePicture));
        }
        Control<Button>("RemoveButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Null(session.Project.TitlePicture);
        while (session.CanUndo) session.Undo();
        Assert.Equal(before, session.Project.ToJson());
    });

    private static uint Sunset(int x, int y)
    {
        var hills = 330 + 40 * Math.Sin(x / 70.0) + 25 * Math.Sin(x / 31.0);
        if (y > hills) return y > hills + 60 ? 0xFF003800 : 0xFF00A000;
        if ((x - 400) * (x - 400) + (y - 230) * (y - 230) < 90 * 90) return 0xFFFFF080;
        var down = Math.Min(1, y / 340.0);
        return 0xFF000000 | (uint)(40 + 215 * down) << 16 | (uint)(120 * down * down) << 8 | (uint)(150 * (1 - down));
    }
}
