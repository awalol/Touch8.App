using System.Runtime.InteropServices;
using Touch8.Core;

namespace Touch8.Windows;

public sealed class LyricPlayback : IDisposable
{
    private readonly WindowsPlayback playback = new();
    private readonly LrcLibLyrics online = new();
    private readonly LyricAnimation animation = new();
    private readonly Dictionary<Track, LyricDocument?> cache = [];
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? lookup;
    private PlaybackSnapshot? snapshot;
    private Track? requestedTrack;
    private LyricDocument? onlineDocument;
    private string? detail;
    private bool sessionReadable;

    public string Status => detail ?? "等待 Windows 媒体会话…";
    public MediaControlsState MediaControls => sessionReadable ? playback.MediaControls : default;

    public Task SendMediaCommandAsync(MediaCommand command) => playback.SendCommandAsync(command, lifetime.Token);

    public NowPlayingFrame? NowPlaying => snapshot is { } current
        ? new(current.Track.Title, current.Track.Artist, current.Artwork)
        : null;

    public LyricFrame Frame(DateTimeOffset now, TimeSpan elapsed, bool reduceMotion)
    {
        var position = snapshot?.PositionAt(now) ?? TimeSpan.Zero;
        string? message = snapshot is not null && onlineDocument is null ? detail : null;
        return animation.Update(onlineDocument, position, elapsed, message, reduceMotion);
    }

    public async Task PollAsync()
    {
        var cancellationToken = lifetime.Token;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(600));
        try
        {
            do
            {
                try
                {
                    var current = await playback.ReadAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    snapshot = current;
                    sessionReadable = true;
                    RefreshTrack(current?.Track, cancellationToken);
                }
                catch (Exception exception) when (exception is COMException or UnauthorizedAccessException)
                {
                    if (cancellationToken.IsCancellationRequested)
                        break;

                    snapshot = null;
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

    private void RefreshTrack(Track? track, CancellationToken cancellationToken)
    {
        if (track == requestedTrack && (track is not null || detail is null))
            return;

        ClearLookup();
        requestedTrack = track;
        if (track is null)
            return;

        detail = "正在查找同步歌词…";
        if (cache.TryGetValue(track, out var document))
        {
            ShowResult(document);
            return;
        }

        lookup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = LoadOnlineAsync(track, lookup.Token);
    }

    private async Task LoadOnlineAsync(Track track, CancellationToken cancellationToken)
    {
        try
        {
            var lyrics = await online.FindAsync(track, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return;

            if (cache.Count >= 64)
                cache.Clear();
            cache[track] = lyrics;
            ShowResult(lyrics);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException
                                          or System.Text.Json.JsonException)
        {
            if (!cancellationToken.IsCancellationRequested)
                detail = "在线歌词暂不可用。";
        }
    }

    private void ShowResult(LyricDocument? document)
    {
        onlineDocument = document;
        detail = document is null ? "暂无同步歌词。" : "已同步 · LRCLIB";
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
}
