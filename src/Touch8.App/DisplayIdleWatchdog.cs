using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Touch8.Windows;

namespace Touch8.App;

internal sealed class DisplayIdleWatchdog : IDisposable
{
    private static readonly TimeSpan MaximumDimDuration = TimeSpan.FromSeconds(7);
    private const double MaximumDimRatio = 0.2;

    private readonly DispatcherQueueTimer timer;
    private readonly Func<bool> interactionInProgress;
    private readonly Action<TouchBarDisplayState> displayStateChanged;
    private TimeSpan timeout;
    private long lastActivity;

    public DisplayIdleWatchdog(DispatcherQueue dispatcher, Func<bool> interactionInProgress,
        Action<TouchBarDisplayState> displayStateChanged)
    {
        this.interactionInProgress = interactionInProgress;
        this.displayStateChanged = displayStateChanged;
        timer = dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += CheckIdle;
    }

    private TouchBarDisplayState displayState;

    public bool IsSleeping => displayState == TouchBarDisplayState.Sleeping;

    public void SetTimeout(TimeSpan value)
    {
        timeout = value;
        ResetActivity();
    }

    public void ResetActivity()
    {
        lastActivity = Stopwatch.GetTimestamp();
        timer.Stop();
        if (timeout > TimeSpan.Zero)
            Schedule(timeout - DimDuration(timeout));
        SetDisplayState(TouchBarDisplayState.Awake);
    }

    private void CheckIdle(DispatcherQueueTimer sender, object args)
    {
        if (timeout <= TimeSpan.Zero || IsSleeping)
            return;

        var remainingUntilSleep = timeout - Stopwatch.GetElapsedTime(lastActivity);
        if (remainingUntilSleep <= TimeSpan.Zero)
        {
            if (interactionInProgress())
                ResetActivity();
            else
                SetDisplayState(TouchBarDisplayState.Sleeping);
            return;
        }

        var dimDuration = DimDuration(timeout);
        if (remainingUntilSleep <= dimDuration)
        {
            SetDisplayState(TouchBarDisplayState.Dimmed);
            Schedule(remainingUntilSleep);
        }
        else
        {
            Schedule(remainingUntilSleep - dimDuration);
        }
    }

    private static TimeSpan DimDuration(TimeSpan timeout) =>
        TimeSpan.FromTicks(Math.Min(MaximumDimDuration.Ticks, (long)(timeout.Ticks * MaximumDimRatio)));

    private void SetDisplayState(TouchBarDisplayState state)
    {
        if (displayState == state)
            return;

        displayState = state;
        displayStateChanged(state);
    }

    private void Schedule(TimeSpan interval)
    {
        timer.Interval = interval;
        timer.Start();
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= CheckIdle;
    }
}
