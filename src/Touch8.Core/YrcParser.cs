using System.Globalization;
using System.Text.RegularExpressions;

namespace Touch8.Core;

public static partial class YrcParser
{
    public static LyricDocument Parse(string source)
    {
        var lines = new List<LyricLine>();
        using var reader = new StringReader(source.TrimStart('\uFEFF'));
        while (reader.ReadLine() is { } raw)
        {
            var body = raw.TrimStart();
            var lineTag = LineTag().Match(body);
            if (!TryReadTiming(lineTag, out var start, out var end))
                continue;

            var words = new List<LyricWord>();
            var wordTags = WordTag().Matches(body, lineTag.Length);
            if (wordTags.Count == 0 || wordTags[0].Index != lineTag.Length)
                continue;

            for (int index = 0; index < wordTags.Count; index++)
            {
                var tag = wordTags[index];
                if (!TryReadTiming(tag, out var wordStart, out var wordEnd) ||
                    (words.Count > 0 && wordStart < words[^1].Start))
                {
                    words.Clear();
                    break;
                }

                int textStart = tag.Index + tag.Length;
                int textEnd = index + 1 < wordTags.Count ? wordTags[index + 1].Index : body.Length;
                if (textStart < textEnd)
                    words.Add(new(wordStart, body[textStart..textEnd]) { End = wordEnd });
            }

            if (words.Any(word => !string.IsNullOrWhiteSpace(word.Text)))
                lines.Add(new(start, string.Concat(words.Select(word => word.Text)), words.AsReadOnly(), end));
        }

        return new(lines);
    }

    private static bool TryReadTiming(Match tag, out TimeSpan start, out TimeSpan end)
    {
        start = end = TimeSpan.Zero;
        if (!tag.Success ||
            !int.TryParse(tag.Groups["start"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture,
                out int milliseconds) ||
            !int.TryParse(tag.Groups["duration"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture,
                out int duration))
            return false;

        start = TimeSpan.FromMilliseconds(milliseconds);
        end = start + TimeSpan.FromMilliseconds(duration);
        return true;
    }

    [GeneratedRegex(@"^\[(?<start>[0-9]+),(?<duration>[0-9]+)\]")]
    private static partial Regex LineTag();

    [GeneratedRegex(@"\((?<start>[0-9]+),(?<duration>[0-9]+),-?[0-9]+\)")]
    private static partial Regex WordTag();
}
