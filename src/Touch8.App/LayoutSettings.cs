using System.Text.Json;
using Touch8.Core;

namespace Touch8.App;

internal static class LayoutSettings
{
    private static readonly string PathToFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Touch8", "layout.json");

    public static (BarLayout Layout, BarBackground Background) Load()
    {
        try
        {
            var json = File.ReadAllText(PathToFile);
            var current = JsonSerializer.Deserialize<StoredLayout>(json);
            if (current?.Layout is { } layout && BarLayout.Slots.All(slot => Enum.IsDefined(layout[slot])))
                return (layout, Enum.IsDefined(current.Background) ? current.Background : BarBackground.None);

            var older = JsonSerializer.Deserialize<BarLayout>(json);
            if (older is not null && BarLayout.Slots.All(slot => Enum.IsDefined(older[slot])))
            {
                if (older == new BarLayout(BarComponent.Empty, BarComponent.Lyrics, BarComponent.Volume,
                    BarComponent.Clock))
                    return (BarLayout.Default, BarBackground.None);

                foreach (var slot in BarLayout.Slots)
                {
                    if (slot != BarSlot.LeftSecondary && older[slot] == BarComponent.Empty)
                        return (older.With(slot, BarComponent.NowPlaying), BarBackground.None);
                }

                return (older, BarBackground.None);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return (BarLayout.Default, BarBackground.None);
        }

        return (BarLayout.Default, BarBackground.None);
    }

    public static void Save(BarLayout layout, BarBackground background)
    {
        var folder = Path.GetDirectoryName(PathToFile)!;
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new StoredLayout(layout, background)));
            File.Move(temporary, PathToFile, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private sealed record StoredLayout(BarLayout Layout, BarBackground Background = BarBackground.None);
}
