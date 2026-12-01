using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace Touch8.App;

internal sealed class DisplayIdleWatchdog : IDisposable
{
    private readonly DispatcherQueueTimer timer;
    private readonly Func<bool> interactionInProgress;
    private readonly Action<bool> sleepChanged;
    private TimeSpan timeout;
    private long lastActivity;

    public DisplayIdleWatchdog(DispatcherQueue dispatcher, Func<bool> interactionInProgress, Action<bool> sleepChanged)
    {
        this.interactionInProgress = interactionInProgress;
        this.sleepChanged = sleepChanged;
        timer = dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += CheckIdle;
    }

    public bool IsSleeping { get; private set; }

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
            Schedule(timeout);
        SetSleeping(false);
    }

    private void CheckIdle(DispatcherQueueTimer sender, object args)
    {
        if (timeout <= TimeSpan.Zero || IsSleeping)
            return;

        var remaining = timeout - Stopwatch.GetElapsedTime(lastActivity);
        if (remaining > TimeSpan.Zero)
            Schedule(remaining);
        else if (interactionInProgress())
            ResetActivity();
        else
            SetSleeping(true);
    }

    private void Schedule(TimeSpan interval)
    {
        timer.Interval = interval;
        timer.Start();
    }

    private void SetSleeping(bool sleeping)
    {
        if (IsSleeping == sleeping)
            return;

        IsSleeping = sleeping;
        sleepChanged(sleeping);
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= CheckIdle;
    }
}
