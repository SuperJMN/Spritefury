using Spritefury.Arena.Godot.Rendering;

namespace Spritefury.Arena.Tests.Godot;

public sealed class GifDecoderTests
{
    /// <summary>
    /// An 8x8 animation of three 80 ms frames on a transparent background: a 2x2 square, red, blue and red, that moves
    /// two pixels to the right in each frame. Frames after the first only store the square.
    /// </summary>
    private static readonly byte[] MovingSquare = Convert.FromBase64String(
        "R0lGODlhCAAIAIEAAAAAAP8AAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQJCAAAACwAAAAACAAIAAAIFAABCBxIsKDBgQEC"
        + "GEx4sKFDgwEBACH5BAkIAAAALAIAAwACAAIAgQAAAAAA/wAAAAAAAAgGAAMIDBAQACH5BAkIAAAALAQAAwACAAIAgQAAAP8AAAAA"
        + "AAAAAAgGAAMIDBAQADs=");

    [Fact]
    public void Decode_AnimatedGif_ProducesRgbaFramesWithTransparency()
    {
        var decoded = GifDecoder.Decode(MovingSquare, allFrames: true);

        Assert.Equal((8, 8), (decoded.Width, decoded.Height));
        Assert.Equal(3, decoded.Frames.Count);
        Assert.All(decoded.Frames, frame => Assert.Equal(0.08d, frame.DelaySeconds, precision: 3));
        Assert.Equal([255, 0, 0, 255], Pixel(decoded.Frames[0].RgbaPixels, 0, 3));
        Assert.Equal(0, Pixel(decoded.Frames[0].RgbaPixels, 7, 7)[3]);
    }

    [Fact]
    public void Decode_PartialFrames_DisposesThePreviousFrame()
    {
        var decoded = GifDecoder.Decode(MovingSquare, allFrames: true);

        var second = decoded.Frames[1].RgbaPixels;
        Assert.Equal(0, Pixel(second, 0, 3)[3]);
        Assert.Equal([0, 0, 255, 255], Pixel(second, 2, 3));
    }

    [Fact]
    public void Decode_SingleFrameMode_StopsAfterFirstFrame()
    {
        var decoded = GifDecoder.Decode(MovingSquare, allFrames: false);

        Assert.Single(decoded.Frames);
        Assert.Equal(8 * 8 * 4, decoded.Frames[0].RgbaPixels.Length);
    }

    [Fact]
    public void Decode_InvalidHeader_ThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => GifDecoder.Decode("NOT_A_GIF_HEADER"u8, allFrames: true));
    }

    private static byte[] Pixel(byte[] rgba, int x, int y) => rgba.AsSpan((y * 8 + x) * 4, 4).ToArray();
}
