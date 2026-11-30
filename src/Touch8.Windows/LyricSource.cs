namespace Touch8.Windows;

public enum LyricSource
{
    Netease,
    LrcLib
}

public static class LyricSourceNames
{
    public static string DisplayName(this LyricSource source) => source switch
    {
        LyricSource.Netease => "网易云音乐",
        LyricSource.LrcLib => "LRCLIB",
        _ => source.ToString()
    };
}
