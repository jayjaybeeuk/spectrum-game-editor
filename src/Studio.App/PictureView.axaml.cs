using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.App;

public partial class PictureView : UserControl
{
    private static readonly FilePickerFileType ImageType =
        new("Images and Spectrum screens") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp", "*.scr"] };
    private const string ScreenExtension = ".scr";

    private sealed record Image(uint[] Pixels, int Width, int Height);

    private EditorSession? _session;
    private bool _refreshing;
    private int _measured;
    /// <summary>The last image imported and what it became, so that it can be converted again another way.</summary>
    private (Image Image, Picture Picture)? _imported;

    public PictureView()
    {
        InitializeComponent();
        ImportButton.Click += async (_, _) => await Choose();
        RemoveButton.Click += (_, _) => Session?.Edit(() => Session.Project.TitlePicture = null, Parts.Picture);
        MessageBox.IsCheckedChanged += (_, _) =>
        {
            if (!_refreshing) Session?.Edit(() => Session.Project.TitlePictureMessage = MessageBox.IsChecked == true, Parts.Picture);
        };
        DotsBox.IsCheckedChanged += (_, _) => ConvertAgain();
        CropBox.IsCheckedChanged += (_, _) => ConvertAgain();
        AttachedToVisualTree += (_, _) => Refresh();
    }

    /// <summary>Where to report trouble.</summary>
    public Action<string> Report { get; set; } = _ => { };

    public EditorSession? Session
    {
        get => _session;
        set
        {
            if (_session is not null) _session.Changed -= Refresh;
            _session = value;
            _imported = null;
            Screen.Session = value;
            if (_session is not null) _session.Changed += Refresh;
            Refresh();
        }
    }

    private async Task Choose()
    {
        if (TopLevel.GetTopLevel(this) is not { } window) return;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a picture", FileTypeFilter = [ImageType] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) Import(path);
    }

    public void Import(string path)
    {
        if (Session is not { } session) return;
        try
        {
            if (Path.GetExtension(path).Equals(ScreenExtension, StringComparison.OrdinalIgnoreCase))
            {
                var picture = new Picture(File.ReadAllBytes(path));
                _imported = null;
                session.Edit(() => session.Project.TitlePicture = picture, Parts.Picture);
            }
            else Use(session, Read(path));
            Report($"Imported {Path.GetFileName(path)}.");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Report($"Could not import {path}: {e.Message}");
        }
    }

    private static Image Read(string path)
    {
        using var file = File.OpenRead(path);
        Bitmap bitmap;
        // The decoder has no exception of its own for a file that it cannot read.
        try { bitmap = new Bitmap(file); }
        catch (Exception e) when (e is not (IOException or UnauthorizedAccessException)) { throw new InvalidDataException("It is not an image that the studio can read."); }
        using (bitmap)
        {
            var (width, height) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
            using var copy = new WriteableBitmap(bitmap.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using var buffer = copy.Lock();
            bitmap.CopyPixels(buffer);
            var pixels = new int[width * height];
            for (var y = 0; y < height; y++)
                System.Runtime.InteropServices.Marshal.Copy(buffer.Address + y * buffer.RowBytes, pixels, y * width, width);
            return new Image((uint[])(object)pixels, width, height);
        }
    }

    private void Use(EditorSession session, Image image)
    {
        var picture = PictureConverter.Convert(image.Pixels, image.Width, image.Height, CropBox.IsChecked == true, DotsBox.IsChecked == true);
        _imported = (image, picture);
        session.Edit(() => session.Project.TitlePicture = picture, Parts.Picture);
    }

    /// <summary>The choices apply to the picture on show, unless it is not the one last imported.</summary>
    private void ConvertAgain()
    {
        if (!_refreshing && Session is { } session && _imported is { } last && last.Picture.Matches(session.Project.TitlePicture)) Use(session, last.Image);
    }

    private void Refresh()
    {
        if (Session is not { } session || !this.IsAttachedToVisualTree()) return; // on another tab
        _refreshing = true;
        RemoveButton.IsEnabled = MessageBox.IsEnabled = session.Project.TitlePicture is not null;
        MessageBox.IsChecked = session.Project.TitlePictureMessage;
        _refreshing = false;
        Measure(session);
    }

    /// <summary>Packing takes long enough to notice, so it happens in the background.</summary>
    private async void Measure(EditorSession session)
    {
        var version = session.Version(Parts.Picture | Parts.Sound);
        if (_measured == version) return;
        _measured = version;
        if (session.Project.TitlePicture is not { } picture)
        {
            SizeText.Text = "";
            return;
        }
        var sound = SoundCompiler.Compile(session.Project);
        var compiled = await Task.Run(() => PictureCompiler.Compile(picture, sound));
        if (_measured == version) SizeText.Text = compiled.Message;
    }
}
