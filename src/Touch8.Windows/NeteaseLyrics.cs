using System.Globalization;
using System.Text;
using System.Text.Json;
using Touch8.Core;

namespace Touch8.Windows;

internal sealed class NeteaseLyrics
{
    private static readonly HttpClient Client = new()
    {
        BaseAddress = new("https://music.163.com"),
        Timeout = TimeSpan.FromSeconds(8)
    };

    private static readonly string[] ArtistSeparators = [",", "，", "、", "/", "&", "＆", ";", "；"];

    public static bool IsPlayer(string player) =>
        player.Contains("cloudmusic", StringComparison.OrdinalIgnoreCase) ||
        player.Contains("netease", StringComparison.OrdinalIgnoreCase) ||
        player.Contains("163music", StringComparison.OrdinalIgnoreCase) ||
        player.Contains("music.163", StringComparison.OrdinalIgnoreCase) ||
        player.Contains("wyy", StringComparison.OrdinalIgnoreCase);

    public static long? ReadSongId(IEnumerable<string> genres)
    {
        foreach (var genre in genres)
        {
            if (genre.StartsWith("NCM-", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(genre.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0)
                return id;
        }

        return null;
    }

    public async Task<LyricDocument?> FindAsync(Track track, CancellationToken cancellationToken)
    {
        var id = track.NeteaseSongId ?? await SearchAsync(track, cancellationToken);
        if (id is null)
            return null;

        try
        {
            using var response = await GetAsync(
                FormattableString.Invariant($"/api/song/lyric/v1?id={id}&lv=-1&yv=-1"), cancellationToken);
            var root = response.RootElement;
            if (IsTrue(root, "nolyric") || IsTrue(root, "uncollected") || IsTrue(root, "pureMusic"))
                return null;

            if (ReadLyrics(root) is { } lyrics)
                return lyrics;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is HttpRequestException or OperationCanceledException or JsonException)
        {
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var legacyResponse = await GetAsync(FormattableString.Invariant($"/api/song/lyric?id={id}&lv=-1"),
            cancellationToken);
        var legacyRoot = legacyResponse.RootElement;
        return IsTrue(legacyRoot, "nolyric") || IsTrue(legacyRoot, "uncollected") ? null : ReadLyrics(legacyRoot);
    }

    private static LyricDocument? ReadLyrics(JsonElement root)
    {
        if (root.TryGetProperty("yrc", out var yrc) && GetText(yrc, "lyric") is { } timedText)
        {
            var timed = YrcParser.Parse(timedText);
            if (timed.Lines.Count > 0)
                return timed;
        }

        if (!root.TryGetProperty("lrc", out var lrc) ||
            GetText(lrc, "lyric") is not { } text)
            return null;

        var document = LrcParser.Parse(text);
        return document.Lines.Any(line => !string.IsNullOrWhiteSpace(line.Text)) ? document : null;
    }

    private static async Task<long?> SearchAsync(Track track, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(track.Artist))
            return null;

        var query = Uri.EscapeDataString($"{track.Title} {track.Artist}");
        using var response = await GetAsync($"/api/cloudsearch/pc?s={query}&type=1&limit=20", cancellationToken);
        if (!response.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object ||
            !result.TryGetProperty("songs", out var songs) || songs.ValueKind != JsonValueKind.Array)
            return null;

        return songs.EnumerateArray()
            .Select(song => Match(song, track))
            .OfType<SongMatch>()
            .OrderByDescending(song => song.AlbumMatches)
            .ThenBy(song => song.DurationDifference)
            .Select(song => (long?)song.Id)
            .FirstOrDefault();
    }

    private static SongMatch? Match(JsonElement song, Track track)
    {
        if (song.ValueKind != JsonValueKind.Object || !SameText(GetText(song, "name"), track.Title) ||
            !song.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number ||
            !id.TryGetInt64(out long songId) || songId <= 0 ||
            !song.TryGetProperty("ar", out var artists) || artists.ValueKind != JsonValueKind.Array)
            return null;

        var names = artists.EnumerateArray()
            .Select(artist => GetText(artist, "name"))
            .OfType<string>()
            .ToArray();
        if (!MatchesArtists(track.Artist, names))
            return null;

        double difference = double.PositiveInfinity;
        if (track.Duration > TimeSpan.Zero && song.TryGetProperty("dt", out var duration) &&
            duration.ValueKind == JsonValueKind.Number && duration.TryGetInt64(out long milliseconds) && milliseconds > 0)
        {
            difference = Math.Abs(track.Duration.TotalMilliseconds - milliseconds);
            if (difference > 5000)
                return null;
        }

        bool albumMatches = !string.IsNullOrWhiteSpace(track.Album) &&
            song.TryGetProperty("al", out var album) && SameText(GetText(album, "name"), track.Album);
        return new(songId, albumMatches, difference);
    }

    private static bool MatchesArtists(string artist, string[] names)
    {
        if (names.Length == 1)
            return SameText(names[0], artist);
        if (names.Length == 0)
            return false;

        var parts = artist.Split(ArtistSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == names.Length &&
            parts.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(names.Select(Normalize));
    }

    private static bool SameText(string? left, string right) =>
        left is not null && string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string value) => value.Normalize(NormalizationForm.FormKC).Trim();

    private static string? GetText(JsonElement value, string property) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var text) &&
        text.ValueKind == JsonValueKind.String ? text.GetString() : null;

    private static bool IsTrue(JsonElement value, string property) =>
        value.TryGetProperty(property, out var flag) && flag.ValueKind == JsonValueKind.True;

    private static async Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.UserAgent.ParseAdd("Touch8/0.1");
        request.Headers.Referrer = Client.BaseAddress;
        using var response = await Client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty("code", out var code) &&
            code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out int status) && status == 200)
            return document;

        document.Dispose();
        throw new HttpRequestException("NetEase Cloud Music returned an unsuccessful API response.");
    }

    private sealed record SongMatch(long Id, bool AlbumMatches, double DurationDifference);
}
