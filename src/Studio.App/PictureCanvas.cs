using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Studio.Core.Model;

namespace Studio.App;

/// <summary>The title screen as the game shows it, twice the size.</summary>
public sealed class PictureCanvas : SessionCanvas
{
    public const int Zoom = 2;
    // Where engine/screens.asm prints its message, in character cells.
    private const string Message = "PRESS SPACE TO START";
    private const int MessageRow = 23, MessageColumn = 6, Cell = 8 * Zoom;
    private static readonly Typeface Fixed = new("Menlo,Consolas,monospace");

    public PictureCanvas() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

    protected override Size MeasureOverride(Size available) => new(Picture.Width * Zoom, Picture.Height * Zoom);

    public override void Render(DrawingContext context)
    {
        if (Session is not { } session) return;
        var area = new Rect(0, 0, Picture.Width * Zoom, Picture.Height * Zoom);
        if (session.Project.TitlePicture is not { } picture)
        {
            context.FillRectangle(new SolidColorBrush(Color.FromRgb(20, 20, 20)), area);
            var none = new FormattedText("No picture. The title screen shows the game's name and the keys.",
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.Gray);
            context.DrawText(none, new Point((area.Width - none.Width) / 2, (area.Height - none.Height) / 2));
            return;
        }
        using var image = Draw(Picture.Width, Picture.Height, (x, y) => picture[x, y]);
        context.DrawImage(image, area);
        if (!session.Project.TitlePictureMessage) return;
        context.FillRectangle(Brushes.Black, new Rect(MessageColumn * Cell, MessageRow * Cell, Message.Length * Cell, Cell));
        for (var i = 0; i < Message.Length; i++)
        {
            var letter = new FormattedText(Message[i].ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Fixed, Cell - 2, Brushes.White);
            context.DrawText(letter, new Point((MessageColumn + i) * Cell + (Cell - letter.Width) / 2, MessageRow * Cell + (Cell - letter.Height) / 2));
        }
    }
}
