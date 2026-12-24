using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio.Core.Model;

namespace Studio.App;

public enum SpriteTool { Ink, Black, Body, Attack }

public static class SpritePaint
{
    public const uint Clear = 0xFF34344E, Ink = 0xFFFFFFFF, Paper = 0xFF000000;

    public static uint Pixel(Sprite sprite, SpriteFrame frame, int x, int y) =>
        frame[x, y] == SpritePixel.Ink ? Ink : frame.IsSolid(x, y, sprite.Outline) ? Paper : Clear;
}

/// <summary>Magnified frame editor. Left button uses the tool, right button undoes what the tool makes.</summary>
public sealed class SpriteCanvas : SessionCanvas
{
    /// <summary>Smaller for a boss, so that all of it can be seen at once.</summary>
    private int Zoom => Session?.Sprite?.Height > 24 ? 10 : 16;
    private SpriteTool _tool;
    private SpritePixel? _painting;
    private (int X, int Y)? _boxStart;
    private bool _showPrevious;

    public SpriteCanvas()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public SpriteTool Tool
    {
        get => _tool;
        set { _tool = value; InvalidateVisual(); }
    }

    public bool ShowPrevious
    {
        get => _showPrevious;
        set { _showPrevious = value; InvalidateVisual(); }
    }

    protected override Size MeasureOverride(Size available) =>
        new((Session?.Sprite?.Width ?? 24) * Zoom, (Session?.Sprite?.Height ?? 24) * Zoom);

    public override void Render(DrawingContext context)
    {
        if (Session?.Sprite is not { } sprite || Session.Frame is not { } frame) return;
        var area = new Rect(0, 0, sprite.Width * Zoom, sprite.Height * Zoom);
        var previous = ShowPrevious && Session.SelectedFrame > 0 ? sprite.Frames[Session.SelectedFrame - 1] : null;
        using var image = Draw(sprite.Width, sprite.Height, (x, y) =>
        {
            var pixel = SpritePaint.Pixel(sprite, frame, x, y);
            return pixel != SpritePaint.Ink && previous?[x, y] == SpritePixel.Ink ? 0xFF8A5A2B : pixel;
        });
        context.DrawImage(image, area);
        Grid(context, area.Width, area.Height, Zoom, 0.12);
        Grid(context, area.Width, area.Height, Zoom * 8, 0.25);
        Outline(context, frame.Hurtbox, Brushes.LimeGreen);
        Outline(context, frame.Hitbox, Brushes.OrangeRed);
    }

    private void Outline(DrawingContext context, Box? box, IBrush brush)
    {
        if (box is { } b)
            context.DrawRectangle(new Pen(brush, 2), new Rect(b.X * Zoom, b.Y * Zoom, b.Width * Zoom, b.Height * Zoom).Deflate(1));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var buttons = e.GetCurrentPoint(this).Properties;
        if (Session?.Frame is not { } frame || (!buttons.IsLeftButtonPressed && !buttons.IsRightButtonPressed)) return;
        Session.BeginEdit();
        e.Pointer.Capture(this);
        var at = Cell(e.GetPosition(this));
        if (Tool is SpriteTool.Ink or SpriteTool.Black)
        {
            _painting = !buttons.IsLeftButtonPressed ? SpritePixel.Clear : Tool == SpriteTool.Ink ? SpritePixel.Ink : SpritePixel.Paper;
            Paint(at);
        }
        else if (buttons.IsLeftButtonPressed)
        {
            _boxStart = at;
            SetBox(frame, at, at);
        }
        else
        {
            if (Tool == SpriteTool.Body) frame.Hurtbox = null; else frame.Hitbox = null;
            Session.Touch(Parts.Sprites);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var at = Cell(e.GetPosition(this));
        if (_painting is not null) Paint(at);
        else if (_boxStart is { } start && Session?.Frame is { } frame) SetBox(frame, start, at);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) => Stop();

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => Stop();

    private void Stop() => (_painting, _boxStart) = (null, null);

    private (int X, int Y) Cell(Point at) => ((int)Math.Floor(at.X / Zoom), (int)Math.Floor(at.Y / Zoom));

    private void Paint((int X, int Y) at)
    {
        if (Session?.Frame is not { } frame || at.X < 0 || at.Y < 0 || at.X >= frame.Width || at.Y >= frame.Height
            || frame[at.X, at.Y] == _painting) return;
        frame[at.X, at.Y] = _painting!.Value;
        Session.Touch(Parts.Sprites);
    }

    private void SetBox(SpriteFrame frame, (int X, int Y) from, (int X, int Y) to)
    {
        int X(int x) => Math.Clamp(x, 0, frame.Width - 1);
        int Y(int y) => Math.Clamp(y, 0, frame.Height - 1);
        var (left, top) = (Math.Min(X(from.X), X(to.X)), Math.Min(Y(from.Y), Y(to.Y)));
        var box = new Box(left, top, Math.Abs(X(from.X) - X(to.X)) + 1, Math.Abs(Y(from.Y) - Y(to.Y)) + 1);
        if (Tool == SpriteTool.Body) frame.Hurtbox = box; else frame.Hitbox = box;
        Session!.Touch(Parts.Sprites);
    }
}

/// <summary>A row of frames. With <see cref="Timeline"/> set it shows the animation's steps instead.</summary>
public sealed class FrameStrip : SessionCanvas
{
    private const int Zoom = 2;
    private const int Cell = 24 * Zoom + 8;
    private const int PerRow = 8;

    public FrameStrip() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

    public bool Timeline { get; set; }

    private int Count => (Timeline ? Session?.Animation?.Steps.Count : Session?.Sprite?.Frames.Count) ?? 0;

    protected override Size MeasureOverride(Size available) => new(PerRow * Cell, Math.Max(1, (Count + PerRow - 1) / PerRow) * (Cell + 16));

    public override void Render(DrawingContext context)
    {
        if (Session?.Sprite is not { } sprite) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        for (var i = 0; i < Count; i++)
        {
            var index = Timeline ? Session.Animation!.Steps[i].Frame : i;
            var frame = sprite.Frames[index];
            var (left, top) = (i % PerRow * Cell + 4, i / PerRow * (Cell + 16) + 4);
            using var image = Draw(sprite.Width, sprite.Height, (x, y) => SpritePaint.Pixel(sprite, frame, x, y));
            context.FillRectangle(new SolidColorBrush(SpritePaint.Clear), new Rect(left, top, 24 * Zoom, 24 * Zoom));
            var zoom = sprite.Height > 24 ? 1 : Zoom;
            context.DrawImage(image, new Rect(left + (zoom < Zoom ? 12 : 0), top + 24 * Zoom - sprite.Height * zoom, sprite.Width * zoom, sprite.Height * zoom));
            var selected = i == (Timeline ? Session.SelectedStep : Session.SelectedFrame);
            context.DrawRectangle(new Pen(selected ? Brushes.White : Brushes.DimGray, selected ? 2 : 1), new Rect(left - 1, top - 1, 24 * Zoom + 2, 24 * Zoom + 2));
            var label = Timeline ? $"{index + 1}: {Session.Animation!.Steps[i].Duration}" : $"{i + 1}";
            context.DrawText(new FormattedText(label, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Typeface.Default, 11, Brushes.LightGray), new Point(left, top + 24 * Zoom + 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var at = e.GetPosition(this);
        var index = (int)(at.Y / (Cell + 16)) * PerRow + (int)(at.X / Cell);
        if (Session is null || at.X < 0 || at.X >= PerRow * Cell || index < 0 || index >= Count) return;
        if (Timeline) Session.SelectAnimation(Session.SelectedAnimation, index);
        else Session.SelectSprite(Session.SelectedSprite, index);
    }
}

/// <summary>Plays the selected animation at game speed, with the weapon in the player's hand.</summary>
public sealed class AnimationPreview : SessionCanvas
{
    private const int Zoom = 5;
    private const int Side = 48;
    private int _time;

    public AnimationPreview()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) }; // one game step
        timer.Tick += (_, _) => { _time++; InvalidateVisual(); };
        AttachedToVisualTree += (_, _) => timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
    }

    private int Rows => Math.Max(32, (Session?.Sprite?.Height ?? 0) + 8);

    protected override Size MeasureOverride(Size available) => new(Side * Zoom, Rows * Zoom);

    /// <summary>The frame shown at a time, repeating.</summary>
    public static int? FrameAt(SpriteAnimation? animation, int time)
    {
        var total = animation?.Steps.Sum(s => s.Duration) ?? 0;
        if (total == 0) return null;
        time %= total;
        foreach (var step in animation!.Steps)
        {
            if (time < step.Duration) return step.Frame;
            time -= step.Duration;
        }
        return null;
    }

    public override void Render(DrawingContext context)
    {
        if (Session?.Sprite is not { } sprite) return;
        var rows = Rows;
        var pixels = new uint[Side * rows];
        Array.Fill(pixels, SpritePaint.Clear);
        var length = Session.Animation?.Steps.Sum(s => s.Duration) ?? 0;
        var time = length == 0 ? 0 : _time % length;
        var (left, top) = ((Side - sprite.Width) / 2 & ~1, rows - 4 - sprite.Height);
        if (sprite.Role == SpriteRole.Player) left = 8;
        Stamp(sprite, FrameAt(Session.Animation, time), left, top);
        if (sprite.Role == SpriteRole.Player && Session.SelectedAnimation == SpriteAnimation.Slash
            && Session.Project.Sprites.FirstOrDefault(s => s.Role == SpriteRole.Weapon) is { } weapon)
            Stamp(weapon, FrameAt(weapon.Animations.FirstOrDefault(a => a.Name == SpriteAnimation.Slash), time),
                left + (weapon.OffsetX & ~1), top + weapon.OffsetY);
        using var image = Draw(Side, rows, (x, y) => pixels[y * Side + x]);
        context.DrawImage(image, new Rect(0, 0, Side * Zoom, rows * Zoom));

        void Stamp(Sprite stamp, int? index, int atX, int atY)
        {
            if (index is not { } frame) return;
            for (var y = 0; y < stamp.Height; y++)
                for (var x = 0; x < stamp.Width; x++)
                {
                    var (px, py) = (atX + x, atY + y);
                    var pixel = SpritePaint.Pixel(stamp, stamp.Frames[frame], x, y);
                    if (pixel != SpritePaint.Clear && px is >= 0 and < Side && py >= 0 && py < rows) pixels[py * Side + px] = pixel;
                }
        }
    }
}
