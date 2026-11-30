using SkiaSharp;

namespace Touch8.Core;

public enum BarComponent
{
    Empty,
    Lyrics,
    Volume,
    Clock,
    NowPlaying,
    MediaControls
}

public enum BarSlot
{
    Left,
    Center,
    Controls,
    Right,
    Media,
    LeftSecondary
}

public sealed record BarLayout(BarComponent Left, BarComponent Center, BarComponent Controls, BarComponent Right,
    BarComponent Media = BarComponent.MediaControls, BarComponent LeftSecondary = BarComponent.Empty)
{
    public static BarLayout Default { get; } = new(BarComponent.NowPlaying, BarComponent.Lyrics,
        BarComponent.Volume, BarComponent.Clock, Media: BarComponent.Empty, LeftSecondary: BarComponent.MediaControls);

    public static IReadOnlyList<BarSlot> Slots { get; } =
        Array.AsReadOnly(new[] { BarSlot.Left, BarSlot.LeftSecondary, BarSlot.Center, BarSlot.Media, BarSlot.Controls,
            BarSlot.Right });

    public BarComponent this[BarSlot slot] => slot switch
    {
        BarSlot.Left => Left,
        BarSlot.LeftSecondary => LeftSecondary,
        BarSlot.Center => Center,
        BarSlot.Media => Media,
        BarSlot.Controls => Controls,
        BarSlot.Right => Right,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public BarLayout With(BarSlot slot, BarComponent component) => slot switch
    {
        BarSlot.Left => this with { Left = component },
        BarSlot.LeftSecondary => this with { LeftSecondary = component },
        BarSlot.Center => this with { Center = component },
        BarSlot.Media => this with { Media = component },
        BarSlot.Controls => this with { Controls = component },
        BarSlot.Right => this with { Right = component },
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };
}

public static class BarGeometry
{
    public const float Width = 1004;
    public const float Height = 30;
    private const float PlaybackTrackInset = 13;
    private const float MinPlaybackPanelWidth = 64;
    private const float PlaybackMetadataWidth = 80;
    private const float Edge = 10;
    private const float Gap = 6;
    private const float MediaKeyWidth = 44;
    private const float MediaKeyGap = 3;

    public static SKRect Bounds(BarLayout layout, BarSlot slot, bool editing = false)
    {
        float leftEnd = Edge + PreferredWidth(layout.Left);
        float leftSecondaryStart = leftEnd + Gap;
        float leftSecondaryEnd = leftSecondaryStart + PreferredWidth(layout.LeftSecondary);
        float rightStart = Width - Edge - PreferredWidth(layout.Right);
        float controlsStart = rightStart - Gap - PreferredWidth(layout.Controls);
        float mediaStart = controlsStart - Gap - PreferredWidth(layout.Media);
        float centerLeft = leftSecondaryEnd + Gap;
        float centerRight = mediaStart - Gap;

        if (slot == BarSlot.Center && layout.Center == BarComponent.Lyrics)
        {
            if (!editing)
            {
                if (layout.LeftSecondary == BarComponent.Empty)
                    centerLeft = layout.Left == BarComponent.Empty ? Edge : leftEnd + Gap;

                if (layout.Media == BarComponent.Empty)
                {
                    centerRight = (layout.Controls, layout.Right) switch
                    {
                        (not BarComponent.Empty, _) => controlsStart - Gap,
                        (_, not BarComponent.Empty) => rightStart - Gap,
                        _ => Width - Edge
                    };
                }
            }

            return new(centerLeft, 2, Math.Max(centerLeft, centerRight), 28);
        }

        return slot switch
        {
            BarSlot.Left => new(Edge, 2, leftEnd, 28),
            BarSlot.LeftSecondary => new(leftSecondaryStart, 2, leftSecondaryEnd, 28),
            BarSlot.Center => CenterBounds(centerLeft, centerRight, layout.Center),
            BarSlot.Media => new(mediaStart, 2, controlsStart - Gap, 28),
            BarSlot.Controls => new(controlsStart, 2, rightStart - Gap, 28),
            BarSlot.Right => new(rightStart, 2, Width - Edge, 28),
            _ => throw new ArgumentOutOfRangeException(nameof(slot))
        };
    }

    private static SKRect CenterBounds(float left, float right, BarComponent component)
    {
        float width = Math.Min(PreferredWidth(component), right - left);
        float start = Math.Clamp((Width - width) / 2, left, Math.Max(left, right - width));
        return new(start, 2, start + width, 28);
    }

    private static float PreferredWidth(BarComponent component) => component switch
    {
        BarComponent.NowPlaying => 158,
        BarComponent.Lyrics => 220,
        BarComponent.Clock => 60,
        BarComponent.MediaControls => 3 * MediaKeyWidth + 2 * MediaKeyGap,
        _ => 57
    };

    public static SKRect MediaKeyBounds(SKRect group, MediaCommand command)
    {
        float width = (group.Width - 2 * MediaKeyGap) / 3;
        float left = group.Left + (int)command * (width + MediaKeyGap);
        return new(left, group.Top, left + width, group.Bottom);
    }

    public static BarSlot? HitTest(BarLayout layout, float x, float y)
    {
        foreach (var slot in BarLayout.Slots)
        {
            if (layout[slot] != BarComponent.Empty && Bounds(layout, slot).Contains(x, y))
                return slot;
        }

        return null;
    }

    public static SKRect SliderBounds(BarLayout layout, BarSlot slot)
    {
        var anchor = Bounds(layout, slot);
        const float panelWidth = 218;
        const float clearance = 24;
        var left = anchor.MidX >= Width / 2 ? anchor.Left - clearance - panelWidth : anchor.Right + clearance;
        return new(left, anchor.Top, left + panelWidth, anchor.Bottom);
    }

    public static SKRect SliderTrack(SKRect panel)
    {
        return new(panel.Left + 30, panel.MidY - 2, panel.Right - 37, panel.MidY + 2);
    }

    private static bool RelocatesMediaForProgress(BarLayout layout) => layout is
    {
        Left: BarComponent.NowPlaying, LeftSecondary: BarComponent.MediaControls,
        Center: BarComponent.Lyrics or BarComponent.Empty, Media: BarComponent.Empty
    };

    public static SKRect MediaControlsBounds(BarLayout layout, BarSlot slot, float playbackExpansion)
    {
        var bounds = Bounds(layout, slot);
        if (slot == BarSlot.LeftSecondary && playbackExpansion > 0 && RelocatesMediaForProgress(layout))
        {
            float destination = Bounds(layout, BarSlot.Media).Right - bounds.Width;
            bounds.Offset((destination - bounds.Left) * playbackExpansion, 0);
        }

        return bounds;
    }

    public static (SKRect Song, SKRect Panel) PlaybackProgressBounds(BarLayout layout, BarSlot songSlot,
        float expansion = 1)
    {
        var song = Bounds(layout, songSlot);
        float right = Width - Edge;
        foreach (var slot in BarLayout.Slots)
        {
            if (layout[slot] == BarComponent.Empty || slot == songSlot ||
                (slot == BarSlot.Center && layout[slot] == BarComponent.Lyrics))
                continue;

            var bounds = layout[slot] == BarComponent.MediaControls ? MediaControlsBounds(layout, slot, 1)
                : Bounds(layout, slot);
            if (bounds.Left >= song.Right)
            {
                right = bounds.Left - Gap;
                break;
            }
        }

        float left = song.Right + Gap;
        if (right - left < MinPlaybackPanelWidth)
        {
            right = song.Right;
            left = Math.Max(song.Left + PlaybackMetadataWidth + Gap, right - MinPlaybackPanelWidth);
            song.Right += (left - Gap - song.Right) * expansion;
        }

        return (song, new(left, song.Top, right, song.Bottom));
    }

    public static SKRect PlaybackProgressTrack(SKRect panel) =>
        new(panel.Left + PlaybackTrackInset, panel.Top + 2, panel.Right - PlaybackTrackInset, panel.Bottom - 2);

    public static SKRect PlaybackProgressReveal(SKRect panel, float expansion) =>
        new(panel.Left, panel.Top, panel.Left + panel.Width * expansion, panel.Bottom);

    public static SKRect PlaybackTimeLabelBounds(SKRect panel, float labelWidth, float thumb, float thumbHalfWidth,
        float finger)
    {
        const float fingerClearance = 18;
        const float thumbGap = 4;
        finger = Math.Clamp(finger, 0, Width);
        float right = finger + fingerClearance;
        float left = finger - fingerClearance - labelWidth;
        float thumbLeft = thumb - thumbHalfWidth - thumbGap;
        float thumbRight = thumb + thumbHalfWidth + thumbGap;
        if (right < thumbRight && right + labelWidth > thumbLeft)
            right = thumbRight;
        if (left + labelWidth > thumbLeft && left < thumbRight)
            left = thumbLeft - labelWidth;

        float start = right >= panel.Left && right + labelWidth <= panel.Right ? right
            : left >= panel.Left && left + labelWidth <= panel.Right ? left
            : right + labelWidth <= Width - Edge ? right : left;
        return new(start, panel.Top + 3, start + labelWidth, panel.Bottom - 3);
    }
}
