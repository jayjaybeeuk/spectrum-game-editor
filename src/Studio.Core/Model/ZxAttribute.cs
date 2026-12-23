namespace Studio.Core.Model;

/// <summary>One 8x8 cell's colours, in the Spectrum's own byte layout (FLASH is not used).</summary>
public readonly record struct ZxAttribute(byte Value)
{
    public ZxAttribute(int ink, int paper, bool bright)
        : this((byte)((ink & 7) | ((paper & 7) << 3) | (bright ? 0x40 : 0))) { }

    public int Ink => Value & 7;
    public int Paper => (Value >> 3) & 7;
    public bool Bright => (Value & 0x40) != 0;

    public uint InkRgb => Rgb(Ink, Bright);
    public uint PaperRgb => Rgb(Paper, Bright);

    /// <summary>0xAARRGGBB. Bright black and normal black are the same colour.</summary>
    public static uint Rgb(int colour, bool bright)
    {
        uint level = bright ? 0xFFu : 0xD7u;
        return 0xFF000000u
            | ((colour & 2) != 0 ? level << 16 : 0)
            | ((colour & 4) != 0 ? level << 8 : 0)
            | ((colour & 1) != 0 ? level : 0);
    }
}
