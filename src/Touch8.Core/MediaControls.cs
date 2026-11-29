namespace Touch8.Core;

public enum MediaCommand
{
    Previous,
    PlayPause,
    Next
}

public readonly record struct MediaControlsState(bool Playing, bool PreviousEnabled, bool PlayPauseEnabled,
    bool NextEnabled)
{
    public bool IsEnabled(MediaCommand command) => command switch
    {
        MediaCommand.Previous => PreviousEnabled,
        MediaCommand.PlayPause => PlayPauseEnabled,
        MediaCommand.Next => NextEnabled,
        _ => false
    };
}
