using System.Globalization;
using System.Text.RegularExpressions;

namespace Touch8.Core;

public static partial class LrcParser
{
    public static LyricDocument Parse(string source)
    {
        var offsetMatch = OffsetTag().Match(source);
        long.TryParse(offsetMatch.Groups[1].Value, CultureInfo.InvariantCulture, out long offsetMilliseconds);
        var offset = TimeSpan.FromMilliseconds(Math.Clamp(offsetMilliseconds, -86_400_000, 86_400_000));
        var lines = new List<LyricLine>();

        using var reader = new StringReader(source.TrimStart('\uFEFF'));
        while (reader.ReadLine() is { } raw)
        {
            var body = raw.Trim();
            var stamps = LineTags().Match(body);
            if (!stamps.Success)
                continue;

            var times = stamps.Groups["time"].Captures.Select(stamp => ParseTime(stamp.Value)).ToArray();
            var lyric = body[stamps.Length..].TrimStart();
            var wordTags = WordTags().Matches(lyric);
            var text = WordTags().Replace(lyric, string.Empty).Trim();

            foreach (var timestamp in times)
            {
                var shift = timestamp - times[0] - offset;
                var words = new List<LyricWord>();
                TimeSpan? end = null;
                if (wordTags.Count > 0 && wordTags[0].Index > 0)
                    words.Add(new(timestamp - offset, lyric[..wordTags[0].Index]));

                for (int index = 0; index < wordTags.Count; index++)
                {
                    var tag = wordTags[index];
                    int next = index + 1 < wordTags.Count ? wordTags[index + 1].Index : lyric.Length;
                    var part = lyric[(tag.Index + tag.Length)..next];
                    var start = ParseTime(tag.Groups["time"].Value) + shift;
                    if (part.Length > 0)
                        words.Add(new(start, part));
                    else if (next == lyric.Length)
                        end = start;
                }

                if (words.Zip(words.Skip(1)).Any(pair => pair.First.Start > pair.Second.Start))
                {
                    words.Clear();
                    end = null;
                }

                lines.Add(new(timestamp - offset, words.Count == 0 ? text : string.Concat(words.Select(word => word.Text)),
                    words.AsReadOnly(), end));
            }
        }

        return new(lines);
    }

    private static TimeSpan ParseTime(string value)
    {
        var separator = value.IndexOf(':');
        var minutes = int.Parse(value.AsSpan(0, separator), CultureInfo.InvariantCulture);
        var seconds = double.Parse(value.AsSpan(separator + 1).ToString().Replace(':', '.'),
            CultureInfo.InvariantCulture);
        return TimeSpan.FromSeconds(minutes * 60 + seconds);
    }

    private const string Timestamp = @"[0-9]{1,4}:[0-5][0-9](?:[.:][0-9]{1,3})?";

    [GeneratedRegex(@"^(?:\[(?<time>" + Timestamp + @")\])+")]
    private static partial Regex LineTags();

    [GeneratedRegex(@"<(?<time>" + Timestamp + @")>")]
    private static partial Regex WordTags();

    [GeneratedRegex(@"(?im)^\s*\[offset:\s*([+-]?\d+)\s*\]")]
    private static partial Regex OffsetTag();
}
