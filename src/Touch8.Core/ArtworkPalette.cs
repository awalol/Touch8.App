using MaterialColorUtilities.ColorAppearance;
using MaterialColorUtilities.Utils;
using SkiaSharp;

namespace Touch8.Core;

public readonly record struct ArtworkPalette(SKColor Highlight, SKColor Unplayed, SKColor Background)
{
    private const int MaxArtworkSize = 4096;

    public static ArtworkPalette? FromArtwork(ReadOnlySpan<byte> bytes)
    {
        const int sampleSize = 48;
        using var bitmap = DecodeArtwork(bytes, sampleSize);
        if (bitmap is null)
            return null;

        float scale = Math.Min(1f, (float)sampleSize / Math.Max(bitmap.Width, bitmap.Height));
        using var sample = scale < 1
            ? bitmap.Resize(new SKSizeI(Math.Max(1, (int)(bitmap.Width * scale)),
                Math.Max(1, (int)(bitmap.Height * scale))), new SKSamplingOptions(SKFilterMode.Linear))
            : null;
        var pixels = (sample ?? bitmap).Pixels.Where(color => color.Alpha == byte.MaxValue)
            .Select(color => (uint)color).ToArray();
        if (pixels.Length == 0)
            return null;

        var seed = Hct.FromInt(ImageUtils.ColorsFromImage(pixels)[0]);
        return new(new SKColor(Hct.From(seed.Hue, seed.Chroma, 88).ToInt()),
            new SKColor(Hct.From(seed.Hue, Math.Min(20, seed.Chroma), 68).ToInt()),
            new SKColor(Hct.From(seed.Hue, Math.Min(32, seed.Chroma), 18).ToInt()));
    }

    internal static SKBitmap? DecodeArtwork(ReadOnlySpan<byte> bytes, int preferredSize = MaxArtworkSize)
    {
        if (bytes.IsEmpty)
            return null;

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width is <= 0 or > MaxArtworkSize ||
            codec.Info.Height is <= 0 or > MaxArtworkSize)
            return null;

        int longestSide = Math.Max(codec.Info.Width, codec.Info.Height);
        if (longestSide <= preferredSize)
            return SKBitmap.Decode(codec);

        float scale = (float)preferredSize / longestSide;
        var size = codec.GetScaledDimensions(scale);
        return SKBitmap.Decode(codec, codec.Info.WithSize(size));
    }
}
