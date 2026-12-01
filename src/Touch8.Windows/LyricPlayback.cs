using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Touch8.Core;

namespace Touch8.Windows;

public sealed class LyricPlayback : IDisposable
{
    private readonly WindowsPlayback playback = new();
    private readonly NeteaseLyrics netease = new();
    private readonly LrcLibLyrics lrcLib = new();
    private readonly LyricAnimation animation = new();
    private readonly LyricTimeline timeline = new();
    private readonly Dictionary<Track, LyricResult?> cache = [];
    private readonly CancellationTokenSource lifetime = new();
    private LyricSource[] sources = Enum.GetValues<LyricSource>();
    private CancellationTokenSource? lookup;
    private Track? requestedTrack;
    private LyricDocument? onlineDocument;
    private string? detail;
    private bool sessionReadable;

    public string Status => timeline.Snapshot is { Track: var track } && track.Duration <= TimeSpan.Zero &&
        NeteaseLyrics.IsPlayer(track.Player)
        ? $"{detail} 播放进度不可用，请配置 InfLink-rs。"
        : detail ?? "等待 Windows 媒体会话…";
    public MediaControlsState MediaControls => sessionReadable ? playback.MediaControls : default;
    public bool HasMovingLyrics => onlineDocument is not null && timeline.Snapshot is { Playing: true, Rate: not 0 };
    public bool SweepLineOnlyLyrics { get; set; }

    public void SetSources(IEnumerable<LyricSource> enabledSources)
    {
        var next = enabledSources.ToArray();
        if (sources.SequenceEqual(next))
            return;

        sources = next;
        cache.Clear();
        RefreshTrack(timeline.Snapshot?.Track, lifetime.Token, force: true);
    }

    public Task SendMediaCommandAsync(MediaCommand command) => playback.SendCommandAsync(command, lifetime.Token);

    public PlaybackSnapshot? CurrentPlayback => timeline.Snapshot;
    public TimeSpan Position => timeline.PositionAt(Stopwatch.GetTimestamp());

    public async Task SeekAsync(PlaybackSnapshot expected, TimeSpan position)
    {
        if (timeline.Snapshot is not { } source || !expected.IsSameTrack(source))
            return;

        if (await playback.SeekAsync(source, position, lifetime.Token) is { } accepted &&
            !lifetime.IsCancellationRequested)
            timeline.ApplySeek(source, accepted, Stopwatch.GetTimestamp());
    }

    public NowPlayingFrame? NowPlaying => timeline.Snapshot is { } current
        ? new(current.Track.Title, current.Track.Artist, current.Artwork, current.Palette)
        : null;

    public LyricFrame Frame(TimeSpan elapsed, bool reduceMotion)
    {
        string? message = timeline.Snapshot is not null && onlineDocument is null ? detail : null;
        return animation.Update(onlineDocument, Position, elapsed, message, reduceMotion, SweepLineOnlyLyrics);
    }

    public async Task PollAsync(Action? onPlaybackActivity = null)
    {
        var cancellationToken = lifetime.Token;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(600));
        PlaybackSnapshot? previous = null;
        try
        {
            do
            {
                try
                {
                    var current = await playback.ReadAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    timeline.Observe(current, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
                    sessionReadable = true;
                    RefreshTrack(current?.Track, cancellationToken);
                    if (current is not null && current.HasActivitySince(previous))
                        onPlaybackActivity?.Invoke();
                    previous = current;
                }
                catch (Exception exception) when (exception is COMException or UnauthorizedAccessException)
                {
                    if (cancellationToken.IsCancellationRequested)
                        break;

                    timeline.Observe(null, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
                    sessionReadable = false;
                    ClearLookup();
                    detail = "暂时无法读取 Windows 播放进度。";
                }
            }
            while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void RefreshTrack(Track? track, CancellationToken cancellationToken, bool force = false)
    {
        if (!force && track == requestedTrack && (track is not null || detail is null))
            return;

        ClearLookup();
        requestedTrack = track;
        if (track is null)
            return;

        if (sources.Length == 0)
        {
            detail = "所有在线歌词源均已关闭。";
            return;
        }

        detail = "正在查找同步歌词…";
        if (cache.TryGetValue(track, out var result))
        {
            ShowResult(result);
            return;
        }

        lookup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = LoadOnlineAsync(track, lookup.Token);
    }

    private async Task LoadOnlineAsync(Track track, CancellationToken cancellationToken)
    {
        try
        {
            var result = await FindLyricsAsync(track, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return;

            if (cache.Count >= 64)
                cache.Clear();
            cache[track] = result;
            ShowResult(result);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException)
        {
            if (!cancellationToken.IsCancellationRequested)
                detail = "在线歌词暂不可用。";
        }
    }

    private async Task<LyricResult?> FindLyricsAsync(Track track, CancellationToken cancellationToken)
    {
        Exception? sourceError = null;
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var document = source switch
                {
                    LyricSource.Netease => await netease.FindAsync(track, cancellationToken),
                    LyricSource.LrcLib => await lrcLib.FindAsync(track, cancellationToken),
                    _ => null
                };
                if (document is not null)
                    return new(document, source);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
                exception is HttpRequestException or OperationCanceledException or JsonException)
            {
                sourceError = exception;
            }
        }

        if (sourceError is not null)
            throw new HttpRequestException("Online lyrics are unavailable.", sourceError);

        return null;
    }

    private void ShowResult(LyricResult? result)
    {
        onlineDocument = result?.Document;
        detail = result is null ? "暂无同步歌词。" : $"歌词来源 · {result.Source.DisplayName()}";
    }

    private void ClearLookup()
    {
        lookup?.Cancel();
        lookup?.Dispose();
        lookup = null;
        onlineDocument = null;
        requestedTrack = null;
        detail = null;
    }

    public void Dispose()
    {
        lifetime.Cancel();
        ClearLookup();
        lifetime.Dispose();
    }

    private sealed record LyricResult(LyricDocument Document, LyricSource Source);
}
