using Studio.Core.Model;

namespace Studio.Core.Build;

/// <param name="FitsIn48K">There is room to keep it on a 48K, which otherwise shows it only until the first game.</param>
public sealed record CompiledPicture(PackedData Packed, bool FitsIn48K, string Message);

/// <summary>
/// Packs the title picture. Everyone sees it load from tape. A 128K then keeps it with the levels.
/// A 48K has room for it only where the effects and title tune leave some.
/// </summary>
public static class PictureCompiler
{
    public static CompiledPicture Compile(Picture picture, CompiledSound sound)
    {
        var packed = Zx0.Pack(picture.Screen.ToArray());
        var (size, room) = (packed.Bytes.Length, EngineFormat.SoundSpace - sound.Size);
        return size <= room
            ? new(packed, true, $"Title picture: {size:N0} bytes, on every title screen")
            : new(packed, false, $"Title picture: {size:N0} bytes, on every title screen of a 128K. A 48K has room to keep {Math.Max(0, room):N0}, "
                + "so it shows the picture until the first game, and the game's name after that.");
    }
}
