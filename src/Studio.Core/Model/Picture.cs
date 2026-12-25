namespace Studio.Core.Model;

/// <summary>A picture that fills the screen, in the Spectrum's own layout: the pixels in its odd order of lines, then the colours.</summary>
public sealed class Picture
{
    public const int Columns = 32, Rows = 24, Width = Columns * 8, Height = Rows * 8;
    public const int PixelBytes = Columns * Height, Size = PixelBytes + Columns * Rows;
    private readonly byte[] _screen;

    public Picture(byte[] screen)
    {
        if (screen.Length != Size) throw new InvalidDataException($"A Spectrum screen has {Size:N0} bytes, and this has {screen.Length:N0}.");
        _screen = (byte[])screen.Clone();
    }

    /// <summary>As in a .scr file.</summary>
    public ReadOnlySpan<byte> Screen => _screen;

    /// <summary>The picture as stored in a project. Kept because every edit saves an undo copy.</summary>
    internal string? Stored { get; set; }

    /// <summary>Where a line of a column is, counted from the start of the screen.</summary>
    public static int PixelOffset(int column, int y) => (y & 0xC0) << 5 | (y & 7) << 8 | (y & 0x38) << 2 | column;

    public static int ColourOffset(int column, int row) => PixelBytes + row * Columns + column;

    /// <summary>0xAARRGGBB</summary>
    public uint this[int x, int y]
    {
        get
        {
            var colours = new ZxAttribute(_screen[ColourOffset(x / 8, y / 8)]);
            return (_screen[PixelOffset(x / 8, y)] << (x & 7) & 0x80) != 0 ? colours.InkRgb : colours.PaperRgb;
        }
    }

    public bool Matches(Picture? other) => other is not null && _screen.AsSpan().SequenceEqual(other._screen);
}
