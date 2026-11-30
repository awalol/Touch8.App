namespace Touch8.Core;

public readonly record struct PlaybackProgressFrame(BarSlot Slot, TimeSpan Position, TimeSpan Duration,
    bool CanSeek, float? PointerX = null, float Expansion = 1, float PressAmount = 0, bool Animating = false);

public sealed class PlaybackProgressAnimation
{
    private PlaybackProgressFrame? visible;
    private Transition expansion;
    private Transition press;

    public PlaybackProgressFrame? Update(PlaybackProgressFrame? target, TimeSpan elapsed, bool animate)
    {
        if (target is { } next && visible is { } previous && previous.Slot != next.Slot)
            Reset();

        float openness = expansion.Update(target is null ? 0 : 1, elapsed, 260, 200, animate);
        float pressed = press.Update(target?.PointerX is null ? 0 : 1, elapsed, 105, 155, animate);
        if (target is null && openness <= 0)
        {
            Reset();
            return null;
        }

        var current = (target ?? visible).GetValueOrDefault();
        current = current with
        {
            PointerX = current.PointerX ?? (pressed > 0 ? visible?.PointerX : null),
            Expansion = openness,
            PressAmount = pressed,
            Animating = openness != expansion.Target || pressed != press.Target
        };
        visible = current;
        return current;
    }

    public void Reset()
    {
        visible = null;
        expansion = default;
        press = default;
    }

    private struct Transition
    {
        private float from;
        private TimeSpan startedAt;
        private TimeSpan duration;
        public float Target { get; private set; }

        public float Update(float target, TimeSpan elapsed, float enterMilliseconds, float exitMilliseconds,
            bool animate)
        {
            if (!animate)
            {
                Target = target;
                duration = TimeSpan.Zero;
                return target;
            }

            if (Target != target)
            {
                from = ValueAt(elapsed);
                Target = target;
                startedAt = elapsed;
                duration = TimeSpan.FromMilliseconds(
                    (target == 1 ? enterMilliseconds : exitMilliseconds) * Math.Abs(target - from));
            }

            return ValueAt(elapsed);
        }

        private readonly float ValueAt(TimeSpan elapsed)
        {
            if (duration == TimeSpan.Zero || elapsed - startedAt >= duration)
                return Target;

            float remaining = 1 - (float)((elapsed - startedAt) / duration);
            return from + (Target - from) * (1 - remaining * remaining * remaining);
        }
    }
}
