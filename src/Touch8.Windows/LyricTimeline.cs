using System.Diagnostics;

namespace Touch8.Windows;

internal sealed class LyricTimeline
{
    private const double CorrectionSeconds = 0.6;
    private const double MaxCorrection = 0.4;

    private long anchorTime;
    private double anchorPosition;
    private double correction;

    public PlaybackSnapshot? Snapshot { get; private set; }

    public void Observe(PlaybackSnapshot? current, DateTimeOffset now, long timestamp)
    {
        var previous = Snapshot;
        if (current is null)
        {
            Snapshot = null;
            return;
        }

        if (previous is null || previous.Track != current.Track)
        {
            Snapshot = current;
            SetAnchor(timestamp, current.PositionAt(now).TotalSeconds);
            return;
        }

        double position = PositionAt(timestamp).TotalSeconds;
        Snapshot = current;
        if (previous.UpdatedAt == current.UpdatedAt && previous.Position == current.Position)
        {
            if (previous.Playing == current.Playing && previous.Rate == current.Rate)
                return;

            SetAnchor(timestamp, position);
            return;
        }

        var referenceTime = !previous.Playing && current.Playing ? current.UpdatedAt : now;
        double reported = current.PositionAt(referenceTime).TotalSeconds;
        double error = reported - position;
        double limit = Math.Min(MaxCorrection, Math.Abs(current.Rate) * CorrectionSeconds * 0.8);
        if (previous.Playing && current.Playing && current.Rate == previous.Rate &&
            Math.Abs(error) <= limit)
        {
            SetAnchor(timestamp, position, error);
        }
        else
        {
            SetAnchor(timestamp, reported);
        }
    }

    public TimeSpan PositionAt(long timestamp)
    {
        if (Snapshot is not { } current)
            return TimeSpan.Zero;

        double elapsed = current.Playing ? Stopwatch.GetElapsedTime(anchorTime, timestamp).TotalSeconds : 0;
        double seconds = anchorPosition + elapsed * current.Rate +
            correction * Math.Clamp(elapsed / CorrectionSeconds, 0, 1);
        if (current.Track.Duration > TimeSpan.Zero)
            seconds = Math.Min(seconds, current.Track.Duration.TotalSeconds);

        return TimeSpan.FromSeconds(Math.Max(0, seconds));
    }

    private void SetAnchor(long timestamp, double position, double error = 0)
    {
        anchorTime = timestamp;
        anchorPosition = position;
        correction = error;
    }
}
