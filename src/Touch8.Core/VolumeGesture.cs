using SkiaSharp;

namespace Touch8.Core;

public readonly record struct VolumePanel(BarSlot Slot, bool Dragging, float Progress = 1);

public sealed class VolumeGesture
{
    public static readonly TimeSpan HoldDuration = TimeSpan.FromMilliseconds(380);
    public const float PressureThreshold = 0.72f;
    private static readonly TimeSpan ReleaseDelay = TimeSpan.FromMilliseconds(1200);
    private const float SwipeThreshold = 18;
    private const float TapSlop = 10;
    private const float DragSlop = 3;
    private const float ExpandMilliseconds = 220;
    private const float CollapseMilliseconds = 170;

    private Contact? contact;
    private TimeSpan? panelHideAt;
    private BarSlot? animatedSlot;
    private TimeSpan transitionStart;
    private float transitionFrom;
    public VolumePanel? Panel { get; private set; }
    public BarSlot? PressedSlot => Panel is null ? contact?.Slot : null;

    public float? Press(BarLayout layout, BarSlot? slot, float x, float y, float? pressure, float level, TimeSpan now)
    {
        HideExpiredPanel(now);
        if (Panel is { } open && BarGeometry.SliderBounds(layout, open.Slot) is var panel && panel.Contains(x, y))
        {
            contact = new(open.Slot, x, y, level, now, BarGeometry.SliderTrack(panel), Absolute: true);
            SetPanel(new(open.Slot, true), now);
            return PositionToLevel(contact.Track, x);
        }

        if (slot is null || slot != Panel?.Slot)
            Cancel(now);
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
        if (Panel is not { Dragging: true })
        {
            if (Math.Abs(y - current.Y) > TapSlop && Math.Abs(y - current.Y) > Math.Abs(delta))
            {
                Cancel(now);
                return null;
            }

            if (pressure is not >= PressureThreshold && now - current.Start < HoldDuration &&
                Math.Abs(delta) < SwipeThreshold)
                return null;

            SetPanel(new(current.Slot, true), now);
        }

        return current.Absolute
            ? PositionToLevel(current.Track, x)
            : Math.Clamp(current.Level + (Math.Abs(delta) > DragSlop ? delta : 0) / current.Track.Width, 0, 1);
    }

    public void Release(float x, float y, TimeSpan now)
    {
        if (Panel is { Dragging: true } dragged)
        {
            SetPanel(dragged with { Dragging = false }, now);
            panelHideAt = now + ReleaseDelay;
        }
        else if (contact is { } current && Panel is null &&
            Math.Abs(x - current.X) <= TapSlop && Math.Abs(y - current.Y) <= TapSlop)
        {
            SetPanel(new(current.Slot, false), now);
        }
        else
        {
            SetPanel(null, now);
        }

        contact = null;
    }

    public void Cancel(TimeSpan now, bool animate = true)
    {
        contact = null;
        SetPanel(null, now);
        if (!animate)
            animatedSlot = null;
    }

    public VolumePanel? Frame(TimeSpan now, bool animate)
    {
        HideExpiredPanel(now);
        if (!animate)
        {
            animatedSlot = Panel?.Slot;
            transitionFrom = Panel is null ? 0 : 1;
            return Panel;
        }

        if (animatedSlot is not { } slot)
            return null;

        float progress = TransitionProgress(now);
        if (Panel is null && progress <= 0)
        {
            animatedSlot = null;
            return null;
        }

        return new(slot, Panel?.Dragging == true, progress);
    }

    private void HideExpiredPanel(TimeSpan now)
    {
        if (panelHideAt is { } hideAt && now >= hideAt)
            SetPanel(null, hideAt);
    }

    private void SetPanel(VolumePanel? panel, TimeSpan now)
    {
        panelHideAt = null;
        if (Panel?.Slot != panel?.Slot)
        {
            var slot = panel?.Slot ?? Panel?.Slot;
            transitionFrom = slot == animatedSlot ? TransitionProgress(now) : 0;
            transitionStart = now;
            animatedSlot = slot;
        }

        Panel = panel;
    }

    private float TransitionProgress(TimeSpan now)
    {
        float target = Panel is null ? 0 : 1;
        float duration = (Panel is null ? CollapseMilliseconds : ExpandMilliseconds) *
            Math.Abs(target - transitionFrom);
        if (duration == 0)
            return target;

        float remaining = 1 - Math.Clamp((float)(now - transitionStart).TotalMilliseconds / duration, 0, 1);
        return target + (transitionFrom - target) * remaining * remaining;
    }

    private static float PositionToLevel(SKRect track, float x) =>
        Math.Clamp((x - track.Left) / track.Width, 0, 1);

    private sealed record Contact(BarSlot Slot, float X, float Y, float Level, TimeSpan Start, SKRect Track,
        bool Absolute);
}
