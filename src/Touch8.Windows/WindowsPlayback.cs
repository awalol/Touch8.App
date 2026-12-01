using System.Runtime.InteropServices;
using Touch8.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Touch8.Windows;

public sealed record Track(string Player, string Title, string Artist, string Album, TimeSpan Duration)
{
    public long? NeteaseSongId { get; init; }
}

public sealed record PlaybackSnapshot(Track Track, TimeSpan Position, DateTimeOffset UpdatedAt, bool Playing,
    double Rate, ReadOnlyMemory<byte> Artwork = default, ArtworkPalette? Palette = null)
{
    internal GlobalSystemMediaTransportControlsSession? Session { get; init; }
    internal (TimeSpan Minimum, TimeSpan Maximum)? SeekRange { get; init; }
    public bool CanSeek => SeekRange is not null;

    public bool IsSameTrack(PlaybackSnapshot? other) =>
        other is not null && Track == other.Track && Equals(Session, other.Session);

    internal bool HasActivitySince(PlaybackSnapshot? previous) =>
        previous is null || !IsSameTrack(previous) || Position != previous.Position ||
        Playing != previous.Playing || Rate != previous.Rate;

    public TimeSpan ClampSeekPosition(TimeSpan position) => SeekRange is { } range
        ? TimeSpan.FromTicks(Math.Clamp(position.Ticks, range.Minimum.Ticks, range.Maximum.Ticks))
        : position;

    public TimeSpan PositionAt(DateTimeOffset now)
    {
        var elapsed = Playing ? (now - UpdatedAt).TotalSeconds * Rate : 0;
        var seconds = Math.Max(0, Position.TotalSeconds + elapsed);
        if (Track.Duration > TimeSpan.Zero)
            seconds = Math.Min(seconds, Track.Duration.TotalSeconds);

        return TimeSpan.FromSeconds(seconds);
    }
}

public sealed class WindowsPlayback
{
    private const int MaxArtworkBytes = 4 * 1024 * 1024;
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private (string Player, string Title, string Artist, string Album, long? NeteaseSongId)? artworkTrack;
    private ReadOnlyMemory<byte> artwork;
    private ArtworkPalette? artworkPalette;
    private DateTimeOffset retryArtworkAt;
    private int seekVersion;

    public MediaControlsState MediaControls { get; private set; }

    public async Task<PlaybackSnapshot?> ReadAsync(CancellationToken cancellationToken)
    {
        manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancellationToken);
        var session = manager.GetCurrentSession();
        var playback = session?.GetPlaybackInfo();
        MediaControls = GetMediaControls(playback);
        var media = session is null ? null : await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        if (string.IsNullOrWhiteSpace(media?.Title))
        {
            artworkTrack = null;
            artwork = default;
            artworkPalette = null;
            return null;
        }

        var timeline = session!.GetTimelineProperties();
        var duration = timeline.EndTime - timeline.StartTime;
        var now = DateTimeOffset.UtcNow;
        var updated = timeline.LastUpdatedTime;
        if (updated == default || updated > now || (duration <= TimeSpan.Zero && now - updated > TimeSpan.FromMinutes(1)))
            updated = now;

        var track = ReadTrack(session, media, duration);
        var identity = (track.Player, track.Title, track.Artist, track.Album, track.NeteaseSongId);
        if (artworkTrack != identity)
        {
            artworkTrack = identity;
            artwork = default;
            artworkPalette = null;
            retryArtworkAt = now;
        }

        if (artwork.IsEmpty && media.Thumbnail is { } thumbnail && now >= retryArtworkAt)
        {
            retryArtworkAt = now + TimeSpan.FromSeconds(3);
            var bytes = await ReadArtworkAsync(thumbnail, cancellationToken);
            if (!bytes.IsEmpty)
            {
                artworkPalette = await Task.Run(() => ArtworkPalette.FromArtwork(bytes.Span), cancellationToken);
                artwork = bytes;
            }
        }

        var rate = NeteaseLyrics.IsPlayer(track.Player) && duration <= TimeSpan.Zero ? 0 : playback?.PlaybackRate ?? 1;
        return new(track, timeline.Position - timeline.StartTime, updated, IsPlaying(playback), rate, artwork,
            artworkPalette)
        {
            Session = session,
            SeekRange = playback?.Controls.IsPlaybackPositionEnabled == true ? GetSeekRange(timeline) : null
        };
    }

    public async Task<TimeSpan?> SeekAsync(PlaybackSnapshot expected, TimeSpan position, CancellationToken cancellationToken)
    {
        int version = ++seekVersion;
        try
        {
            var session = manager?.GetCurrentSession();
            if (!expected.CanSeek || session is null || !Equals(session, expected.Session))
                return null;

            var media = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
            if (version != seekVersion || media is null || !Equals(manager?.GetCurrentSession(), session) ||
                session.GetPlaybackInfo()?.Controls.IsPlaybackPositionEnabled != true)
                return null;

            var timeline = session.GetTimelineProperties();
            if (GetSeekRange(timeline) is not { } range ||
                ReadTrack(session, media, timeline.EndTime - timeline.StartTime) != expected.Track)
                return null;

            var relative = Math.Clamp(position.Ticks, range.Minimum.Ticks, range.Maximum.Ticks);
            var accepted = await session.TryChangePlaybackPositionAsync(timeline.StartTime.Ticks + relative)
                .AsTask(cancellationToken);
            return accepted && version == seekVersion ? TimeSpan.FromTicks(relative) : null;
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException
                                          || exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private static (TimeSpan Minimum, TimeSpan Maximum)? GetSeekRange(
        GlobalSystemMediaTransportControlsSessionTimelineProperties timeline)
    {
        var start = timeline.StartTime;
        long minimum = Math.Max(start.Ticks, timeline.MinSeekTime.Ticks);
        long maximum = Math.Min(timeline.EndTime.Ticks, timeline.MaxSeekTime.Ticks);
        return minimum < maximum
            ? (TimeSpan.FromTicks(minimum - start.Ticks), TimeSpan.FromTicks(maximum - start.Ticks))
            : null;
    }

    private static Track ReadTrack(GlobalSystemMediaTransportControlsSession session,
        GlobalSystemMediaTransportControlsSessionMediaProperties media, TimeSpan duration)
    {
        var player = session.SourceAppUserModelId;
        return new(player, media.Title, media.Artist ?? string.Empty, media.AlbumTitle ?? string.Empty, duration)
        {
            NeteaseSongId = NeteaseLyrics.IsPlayer(player) && media.Genres is { } genres
                ? NeteaseLyrics.ReadSongId(genres) : null
        };
    }

    public async Task SendCommandAsync(MediaCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var session = manager?.GetCurrentSession();
            if (session is null)
                return;

            var playback = session.GetPlaybackInfo();
            var controls = playback?.Controls;
            if (controls is null || !GetMediaControls(playback).IsEnabled(command))
                return;

            var request = command switch
            {
                MediaCommand.Previous => session.TrySkipPreviousAsync(),
                MediaCommand.Next => session.TrySkipNextAsync(),
                MediaCommand.PlayPause when controls.IsPlayPauseToggleEnabled => session.TryTogglePlayPauseAsync(),
                MediaCommand.PlayPause when IsPlaying(playback) => session.TryPauseAsync(),
                MediaCommand.PlayPause => session.TryPlayAsync(),
                _ => throw new ArgumentOutOfRangeException(nameof(command))
            };
            await request.AsTask(cancellationToken);
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException
                                          || exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static MediaControlsState GetMediaControls(GlobalSystemMediaTransportControlsSessionPlaybackInfo? playback)
    {
        if (playback?.Controls is not { } controls)
            return default;

        bool playing = IsPlaying(playback);
        return new(playing, controls.IsPreviousEnabled,
            controls.IsPlayPauseToggleEnabled || (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled),
            controls.IsNextEnabled);
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSessionPlaybackInfo? playback) =>
        playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    private static async Task<ReadOnlyMemory<byte>> ReadArtworkAsync(IRandomAccessStreamReference thumbnail,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(850));
        try
        {
            using var image = await thumbnail.OpenReadAsync().AsTask(timeout.Token);
            if (image.Size is 0 or > MaxArtworkBytes)
                return default;

            var bytes = new byte[(int)image.Size];
            using var stream = image.AsStreamForRead();
            await stream.ReadExactlyAsync(bytes, timeout.Token);
            return bytes;
        }
        catch (Exception exception) when (exception is IOException or COMException or UnauthorizedAccessException
                                          || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return default;
        }
    }
}
