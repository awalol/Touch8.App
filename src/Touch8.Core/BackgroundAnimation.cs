using SkiaSharp;

namespace Touch8.Core;

public readonly record struct BackgroundArtwork(SKColor? Color, ReadOnlyMemory<byte> Cover)
{
    internal static BackgroundArtwork From(BarBackground mode, NowPlayingFrame? track) => mode switch
    {
        BarBackground.ArtworkColor => new(track?.Palette?.Background, default),
        BarBackground.BlurredArtwork => new(null, track?.Artwork ?? default),
        _ => default
    };
}

public readonly record struct BackgroundFade(BackgroundArtwork Previous, BackgroundArtwork Current, float Progress);

public sealed class BackgroundAnimation
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(320);
    private BarBackground mode;
    private BackgroundArtwork current;
    private BackgroundArtwork? previous;
    private TimeSpan startedAt;

    public BackgroundFade? Update(BarBackground background, NowPlayingFrame? track, TimeSpan elapsed, bool reduceMotion)
    {
        var next = BackgroundArtwork.From(background, track);
        if (reduceMotion || mode != background)
        {
            mode = background;
            current = next;
            previous = null;
            return null;
        }

        if (Frame(elapsed) is { Progress: < 1 } running)
            return running;

        if (current == next)
        {
            previous = null;
            return null;
        }

        previous = current;
        current = next;
        startedAt = elapsed;
        return Frame(elapsed);
    }

    public BackgroundFade? Frame(TimeSpan elapsed)
    {
        if (previous is not { } outgoing)
            return null;

        float progress = (float)Math.Clamp((elapsed - startedAt) / Duration, 0, 1);
        return new(outgoing, current, progress * progress * (3 - 2 * progress));
    }
}
