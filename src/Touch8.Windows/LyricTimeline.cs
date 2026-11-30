using System.Diagnostics;

namespace Touch8.Windows;

internal sealed class LyricTimeline
{
    private const double CorrectionSeconds = 0.6;
    private const double MaxCorrection = 0.4;
    private static readonly TimeSpan SeekConfirmationTimeout = TimeSpan.FromSeconds(2);

    private long anchorTime;
    private double anchorPosition;
    private double correction;
    private long? lastSeek;

    public PlaybackSnapshot? Snapshot { get; private set; }

    public void Observe(PlaybackSnapshot? current, DateTimeOffset now, long timestamp)
    {
        var previous = Snapshot;
        if (current is null)
        {
            Snapshot = null;
            lastSeek = null;
            return;
        }

        if (previous is null || !current.IsSameTrack(previous))
        {
            Snapshot = current;
            lastSeek = null;
            SetAnchor(timestamp, current.PositionAt(now).TotalSeconds);
            return;
        }

        double position = PositionAt(timestamp).TotalSeconds;
        Snapshot = current;
        if (SameReportedPosition(previous, current))
        {
            if (lastSeek is { } seek && Stopwatch.GetElapsedTime(seek, timestamp) >= SeekConfirmationTimeout)
            {
                lastSeek = null;
                SetAnchor(timestamp, current.PositionAt(now).TotalSeconds);
                return;
            }

            if (previous.Playing == current.Playing && previous.Rate == current.Rate)
                return;

            SetAnchor(timestamp, position);
            return;
        }

        lastSeek = null;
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

    public void ApplySeek(PlaybackSnapshot source, TimeSpan position, long timestamp)
    {
        if (Snapshot is { } current && source.IsSameTrack(current) && SameReportedPosition(source, current))
        {
            lastSeek = timestamp;
            SetAnchor(timestamp, position.TotalSeconds);
        }
    }

    private static bool SameReportedPosition(PlaybackSnapshot previous, PlaybackSnapshot current) =>
        previous.UpdatedAt == current.UpdatedAt && previous.Position == current.Position;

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
