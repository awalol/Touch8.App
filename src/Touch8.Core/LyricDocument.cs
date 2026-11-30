namespace Touch8.Core;

public sealed record LyricWord(TimeSpan Start, string Text)
{
    public TimeSpan? End { get; init; }
}

public sealed record LyricLine(TimeSpan Start, string Text, IReadOnlyList<LyricWord> Words, TimeSpan? End = null);

public sealed class LyricDocument(IEnumerable<LyricLine> lines)
{
    public IReadOnlyList<LyricLine> Lines { get; } = Array.AsReadOnly(lines.OrderBy(line => line.Start)
        .GroupBy(line => line.Start)
        .Select(group => group.OrderByDescending(line => line.Words.Count).First())
        .ToArray());

    public int FindLine(TimeSpan position)
    {
        int low = 0;
        int high = Lines.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (Lines[middle].Start <= position)
                low = middle + 1;
            else
                high = middle;
        }

        return low - 1;
    }
}

public sealed record LyricSweep(LyricLine Line, int CompletedWords, float Progress)
{
    public bool HighlightWholeLine { get; init; }
}

public readonly record struct LyricFrame(LyricSweep? Current, LyricSweep? Previous, float Transition, string? Message);

public sealed class LyricAnimation
{
    private static readonly TimeSpan RollDuration = TimeSpan.FromMilliseconds(320);
    private LyricDocument? document;
    private int currentIndex = -1;
    private int previousIndex = -1;
    private TimeSpan lastPosition;
    private TimeSpan rollStart;
    private TimeSpan rollDuration;

    public LyricFrame Update(LyricDocument? next, TimeSpan position, TimeSpan now, string? message,
        bool reduceMotion = false, bool sweepLineOnlyLyrics = false)
    {
        int index = next?.FindLine(position) ?? -1;
        bool reset = !ReferenceEquals(document, next) || (position - lastPosition).Duration() > TimeSpan.FromSeconds(1.2);
        if (reset || reduceMotion || next is null)
        {
            previousIndex = -1;
        }
        else if (index != currentIndex)
        {
            previousIndex = currentIndex >= 0 && index == currentIndex + 1 ? currentIndex : -1;
            rollStart = now;
            rollDuration = RollDuration;
            if (index + 1 < next.Lines.Count)
            {
                var untilNextLine = next.Lines[index + 1].Start - position;
                if (untilNextLine < rollDuration)
                    rollDuration = untilNextLine;
            }
        }

        document = next;
        currentIndex = index;
        lastPosition = position;

        if (next is null || index < 0 || string.IsNullOrWhiteSpace(next.Lines[index].Text))
            return new(null, null, 1, message);

        float progress = previousIndex < 0 ? 1 : Math.Clamp((float)((now - rollStart) / rollDuration), 0, 1);
        if (progress >= 1)
            previousIndex = -1;
        var previous = previousIndex >= 0 ? Sweep(next, previousIndex, position, sweepLineOnlyLyrics) : null;
        return new(Sweep(next, index, position, sweepLineOnlyLyrics), previous, progress, null);
    }

    private static LyricSweep Sweep(LyricDocument lyrics, int index, TimeSpan position, bool sweepLineOnlyLyrics)
    {
        var line = lyrics.Lines[index];
        if (line.Words.Count == 0 && !sweepLineOnlyLyrics)
            return new(line, 0, 1) { HighlightWholeLine = true };

        var end = line.End ?? (index + 1 < lyrics.Lines.Count
            ? lyrics.Lines[index + 1].Start
            : (line.Words.Count == 0 ? line.Start : line.Words[^1].Start) + TimeSpan.FromSeconds(4));

        if (line.Words.Count == 0)
            return new(line, 0, Fraction(position, line.Start, end));

        int wordIndex = 0;
        while (wordIndex + 1 < line.Words.Count && line.Words[wordIndex + 1].Start <= position)
            wordIndex++;

        var word = line.Words[wordIndex];
        var wordEnd = word.End ?? (wordIndex + 1 < line.Words.Count ? line.Words[wordIndex + 1].Start : end);
        return new(line, wordIndex, Fraction(position, word.Start, wordEnd));
    }

    private static float Fraction(TimeSpan at, TimeSpan start, TimeSpan end)
    {
        if (end <= start)
            return at >= start ? 1 : 0;

        return Math.Clamp((float)((at - start) / (end - start)), 0, 1);
    }
}
