using Studio.Core.Model;

namespace Studio.Core.Build;

/// <summary>Makes any image into a Spectrum screen, which has two colours of the same brightness in each 8x8 cell.</summary>
public static class PictureConverter
{
    // How much each part of a colour counts. Differences in green are the easiest to see.
    private const double RedWeight = 3, GreenWeight = 4, BlueWeight = 2;
    /// <summary>How much coarse dots count against a pair of colours. Without this, black and white would stand in for any grey.</summary>
    private const double DotPenalty = 0.3;
    private static readonly int[] DotOrder = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    private readonly record struct Colour(double Red, double Green, double Blue)
    {
        public static Colour From(uint rgb) => new((rgb >> 16 & 255) * RedScale, (rgb >> 8 & 255) * GreenScale, (rgb & 255) * BlueScale);
        public static Colour operator -(Colour a, Colour b) => new(a.Red - b.Red, a.Green - b.Green, a.Blue - b.Blue);
        public double Dot(Colour other) => Red * other.Red + Green * other.Green + Blue * other.Blue;
        private static readonly double RedScale = Math.Sqrt(RedWeight), GreenScale = Math.Sqrt(GreenWeight), BlueScale = Math.Sqrt(BlueWeight);
    }

    /// <param name="pixels">0xAARRGGBB, a row at a time. Anything see-through is seen against black.</param>
    /// <param name="crop">Fill the screen and lose what does not fit. Otherwise all of the image shows, with black at the sides or above and below.</param>
    /// <param name="dots">Mix each cell's two colours in a pattern of dots, for shades between them.</param>
    public static Picture Convert(uint[] pixels, int width, int height, bool crop = true, bool dots = true)
    {
        if (width < 1 || height < 1 || pixels.Length != width * height) throw new InvalidDataException("The image is empty.");
        var image = Resize(pixels, width, height, crop);
        var screen = new byte[Picture.Size];
        for (var row = 0; row < Picture.Rows; row++)
            for (var column = 0; column < Picture.Columns; column++)
                ConvertCell(image, column, row, dots, screen);
        return new Picture(screen);
    }

    /// <summary>Each pixel of the result is the average of the area it covers.</summary>
    private static uint[] Resize(uint[] pixels, int width, int height, bool crop)
    {
        var (across, down) = (width / (double)Picture.Width, height / (double)Picture.Height);
        var step = crop ? Math.Min(across, down) : Math.Max(across, down); // image pixels to one of the Spectrum's
        var (left, top) = ((width - Picture.Width * step) / 2, (height - Picture.Height * step) / 2);
        var columns = Enumerable.Range(0, Picture.Width).Select(x => Covered(left + x * step, step, width)).ToArray();
        var result = new uint[Picture.Width * Picture.Height];
        Parallel.For(0, Picture.Height, y =>
        {
            var lines = Covered(top + y * step, step, height);
            for (var x = 0; x < Picture.Width; x++)
            {
                double red = 0, green = 0, blue = 0;
                foreach (var (line, lineShare) in lines)
                    foreach (var (column, columnShare) in columns[x])
                    {
                        var pixel = pixels[line * width + column];
                        var share = lineShare * columnShare * (pixel >> 24) / 255;
                        red += (pixel >> 16 & 255) * share;
                        green += (pixel >> 8 & 255) * share;
                        blue += (pixel & 255) * share;
                    }
                result[y * Picture.Width + x] = 0xFF000000 | (uint)Math.Round(red) << 16 | (uint)Math.Round(green) << 8 | (uint)Math.Round(blue);
            }
        });
        return result;
    }

    /// <summary>The image's pixels under a stretch of it, and how much of the stretch each fills. Those off the edge are left out.</summary>
    private static (int At, double Share)[] Covered(double from, double length, int count)
    {
        const double sliver = 1e-9; // from rounding
        var covered = new List<(int, double)>();
        for (var at = Math.Max(0, (int)Math.Floor(from + sliver)); at < count && at < from + length - sliver; at++)
            covered.Add((at, (Math.Min(at + 1, from + length) - Math.Max(at, from)) / length));
        return [.. covered];
    }

    private static void ConvertCell(uint[] image, int column, int row, bool dots, byte[] screen)
    {
        Span<Colour> cell = stackalloc Colour[64];
        for (var i = 0; i < 64; i++) cell[i] = Colour.From(image[(row * 8 + i / 8) * Picture.Width + column * 8 + i % 8]);

        var (best, least) = (new ZxAttribute(0), double.MaxValue);
        for (var bright = 0; bright < 2; bright++)
            for (var paper = 0; paper < 8; paper++)
                for (var ink = paper; ink < 8; ink++)
                {
                    var (from, line) = Ends(new ZxAttribute(ink, paper, bright == 1));
                    var length = line.Dot(line);
                    var error = 0.0;
                    for (var i = 0; i < 64 && error < least; i++)
                    {
                        var share = InkShare(cell[i], from, line, length);
                        if (!dots) share = Math.Round(share);
                        var off = cell[i] - from;
                        var miss = new Colour(off.Red - line.Red * share, off.Green - line.Green * share, off.Blue - line.Blue * share);
                        error += miss.Dot(miss) + DotPenalty * share * (1 - share) * length;
                    }
                    if (error < least) (best, least) = (new ZxAttribute(ink, paper, bright == 1), error);
                }

        screen[Picture.ColourOffset(column, row)] = best.Value;
        var (start, towards) = Ends(best);
        for (var i = 0; i < 64; i++)
        {
            var most = dots ? (DotOrder[(i / 8 & 3) * 4 + (i & 3)] + 0.5) / DotOrder.Length : 0.5;
            if (InkShare(cell[i], start, towards, towards.Dot(towards)) > most)
                screen[Picture.PixelOffset(column, row * 8 + i / 8)] |= (byte)(0x80 >> i % 8);
        }
    }

    private static (Colour Paper, Colour ToInk) Ends(ZxAttribute colours)
    {
        var paper = Colour.From(colours.PaperRgb);
        return (paper, Colour.From(colours.InkRgb) - paper);
    }

    /// <summary>How much ink comes nearest to a colour when it is mixed with the paper, from 0 to 1.</summary>
    private static double InkShare(Colour colour, Colour paper, Colour toInk, double length) =>
        length == 0 ? 0 : Math.Clamp((colour - paper).Dot(toInk) / length, 0, 1);
}
