using System.Text.Json;
using Touch8.Core;
using Touch8.Windows;

namespace Touch8.App;

internal readonly record struct LyricSourceSetting(LyricSource Source, bool Enabled);

internal static class LayoutSettings
{
    public const int DefaultScreenOffSeconds = 60;
    public const int MaxScreenOffSeconds = 3600;

    private static readonly string PathToFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Touch8", "layout.json");

    public static (BarLayout Layout, BarBackground Background, List<LyricSourceSetting> LyricSources,
        bool SweepLineOnlyLyrics, int ScreenOffSeconds) Load()
    {
        try
        {
            var json = File.ReadAllText(PathToFile);
            var current = JsonSerializer.Deserialize<StoredLayout>(json);
            if (current?.Layout is { } layout && BarLayout.Slots.All(slot => Enum.IsDefined(layout[slot])))
                return (layout, Enum.IsDefined(current.Background) ? current.Background : BarBackground.None,
                    ResolveLyricSources(current.LyricSources), current.SweepLineOnlyLyrics,
                    current.ScreenOffSeconds is >= 0 and <= MaxScreenOffSeconds
                        ? current.ScreenOffSeconds : DefaultScreenOffSeconds);

            var older = JsonSerializer.Deserialize<BarLayout>(json);
            if (older is not null && BarLayout.Slots.All(slot => Enum.IsDefined(older[slot])))
            {
                if (older == new BarLayout(BarComponent.Empty, BarComponent.Lyrics, BarComponent.Volume,
                    BarComponent.Clock))
                    return (BarLayout.Default, BarBackground.None, ResolveLyricSources(), false, DefaultScreenOffSeconds);

                foreach (var slot in BarLayout.Slots)
                {
                    if (slot != BarSlot.LeftSecondary && older[slot] == BarComponent.Empty)
                        return (older.With(slot, BarComponent.NowPlaying), BarBackground.None, ResolveLyricSources(),
                            false, DefaultScreenOffSeconds);
                }

                return (older, BarBackground.None, ResolveLyricSources(), false, DefaultScreenOffSeconds);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return (BarLayout.Default, BarBackground.None, ResolveLyricSources(), false, DefaultScreenOffSeconds);
        }

        return (BarLayout.Default, BarBackground.None, ResolveLyricSources(), false, DefaultScreenOffSeconds);
    }

    public static void Save(BarLayout layout, BarBackground background, IReadOnlyList<LyricSourceSetting> lyricSources,
        bool sweepLineOnlyLyrics, int screenOffSeconds)
    {
        var folder = Path.GetDirectoryName(PathToFile)!;
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");
        try
        {
            var settings = new StoredLayout(layout, background, lyricSources, sweepLineOnlyLyrics, screenOffSeconds);
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, PathToFile, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static List<LyricSourceSetting> ResolveLyricSources(IReadOnlyList<LyricSourceSetting>? stored = null) =>
        (stored ?? []).Where(setting => Enum.IsDefined(setting.Source))
            .Concat(Enum.GetValues<LyricSource>().Select(source => new LyricSourceSetting(source, true)))
            .DistinctBy(setting => setting.Source)
            .ToList();

    private sealed record StoredLayout(BarLayout Layout, BarBackground Background = BarBackground.None,
        IReadOnlyList<LyricSourceSetting>? LyricSources = null, bool SweepLineOnlyLyrics = false,
        int ScreenOffSeconds = DefaultScreenOffSeconds);
}
