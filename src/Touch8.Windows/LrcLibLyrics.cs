using System.Net;
using System.Text.Json;
using Touch8.Core;

namespace Touch8.Windows;

public sealed class LrcLibLyrics
{
    private static readonly HttpClient Client = new()
    {
        BaseAddress = new("https://lrclib.net"),
        Timeout = TimeSpan.FromSeconds(8)
    };

    public async Task<LyricDocument?> FindAsync(Track track, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(track.Artist))
            return null;

        var query = $"?track_name={Uri.EscapeDataString(track.Title)}&artist_name={Uri.EscapeDataString(track.Artist)}";
        if (!string.IsNullOrWhiteSpace(track.Album))
            query += $"&album_name={Uri.EscapeDataString(track.Album)}";
        if (track.Duration.TotalSeconds is >= 1 and <= 3600)
            query += FormattableString.Invariant($"&duration={Math.Round(track.Duration.TotalSeconds):0}");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/get" + query);
        request.Headers.UserAgent.ParseAdd("Touch8/0.1");
        using var response = await Client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var result = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        if (!result.RootElement.TryGetProperty("syncedLyrics", out var lyric) ||
            lyric.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(lyric.GetString()))
            return null;

        var document = LrcParser.Parse(lyric.GetString()!);
        return document.Lines.Count > 0 ? document : null;
    }
}
