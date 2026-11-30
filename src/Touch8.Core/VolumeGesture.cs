using SkiaSharp;

namespace Touch8.Core;

public readonly record struct VolumePanel(BarSlot Slot, bool Dragging);

public sealed class VolumeGesture
{
    public static readonly TimeSpan HoldDuration = TimeSpan.FromMilliseconds(380);
    public const float PressureThreshold = 0.72f;
    private const float SwipeThreshold = 18;
    private const float TapSlop = 10;
    private const float DragSlop = 3;

    private Contact? contact;
    public VolumePanel? Panel { get; private set; }
    public BarSlot? PressedSlot => Panel is null ? contact?.Slot : null;

    public float? Press(BarLayout layout, BarSlot? slot, float x, float y, float? pressure, float level, TimeSpan now)
    {
        if (Panel is { } open && BarGeometry.SliderBounds(layout, open.Slot) is var panel && panel.Contains(x, y))
        {
            contact = new(open.Slot, x, y, level, now, BarGeometry.SliderTrack(panel), Absolute: true);
            Panel = new(open.Slot, true);
            return PositionToLevel(contact.Track, x);
        }

        Cancel();
        if (slot is not { } target)
            return null;

        contact = new(target, x, y, level, now, BarGeometry.SliderTrack(BarGeometry.SliderBounds(layout, target)),
            Absolute: false);
        return Move(x, y, pressure, now);
    }

    public float? Move(float x, float y, float? pressure, TimeSpan now)
    {
        if (contact is not { } current)
            return null;

        var delta = x - current.X;
        if (Panel is null)
        {
            if (Math.Abs(y - current.Y) > TapSlop && Math.Abs(y - current.Y) > Math.Abs(delta))
            {
                Cancel();
                return null;
            }

            if (pressure is not >= PressureThreshold && now - current.Start < HoldDuration &&
                Math.Abs(delta) < SwipeThreshold)
                return null;

            Panel = new(current.Slot, true);
        }

        return current.Absolute
            ? PositionToLevel(current.Track, x)
            : Math.Clamp(current.Level + (Math.Abs(delta) > DragSlop ? delta : 0) / current.Track.Width, 0, 1);
    }

    public void Release(float x, float y)
    {
        if (contact is { } current && Panel is null &&
            Math.Abs(x - current.X) <= TapSlop && Math.Abs(y - current.Y) <= TapSlop)
        {
            Panel = new(current.Slot, false);
        }
        else
        {
            Panel = null;
        }

        contact = null;
    }

    public void Cancel()
    {
        contact = null;
        Panel = null;
    }

    private static float PositionToLevel(SKRect track, float x) =>
        Math.Clamp((x - track.Left) / track.Width, 0, 1);

    private sealed record Contact(BarSlot Slot, float X, float Y, float Level, TimeSpan Start, SKRect Track,
        bool Absolute);
}
