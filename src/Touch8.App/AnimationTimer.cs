using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.Win32.SafeHandles;

namespace Touch8.App;

internal sealed class AnimationTimer : IDisposable
{
    private const int IntervalMilliseconds = 16;
    private const uint HighResolution = 0x00000002;
    private const uint SynchronizeAndModifyState = 0x00100002;

    private readonly DispatcherQueue dispatcher;
    private readonly DispatcherQueueHandler dispatchTick;
    private readonly WaitHandle timer;
    private readonly RegisteredWaitHandle registration;
    private int tickPending;

    private AnimationTimer(DispatcherQueue dispatcher, Action tick, SafeWaitHandle handle)
    {
        this.dispatcher = dispatcher;
        dispatchTick = () =>
        {
            Volatile.Write(ref tickPending, 0);
            if (IsRunning)
                tick();
        };
        timer = new TimerHandle(handle);
        registration = ThreadPool.RegisterWaitForSingleObject(timer, (_, _) => ScheduleTick(), null,
            Timeout.Infinite, executeOnlyOnce: false);
    }

    public bool IsRunning { get; private set; }

    public static AnimationTimer? TryCreate(DispatcherQueue dispatcher, Action tick)
    {
        var handle = CreateWaitableTimerExW(0, null, HighResolution, SynchronizeAndModifyState);
        if (!handle.IsInvalid)
            return new(dispatcher, tick, handle);

        handle.Dispose();
        return null;
    }

    public bool Start()
    {
        long dueTime = -IntervalMilliseconds * TimeSpan.TicksPerMillisecond;
        IsRunning = SetWaitableTimer(timer.SafeWaitHandle, in dueTime, IntervalMilliseconds, 0, 0, false);
        return IsRunning;
    }

    public void Stop()
    {
        IsRunning = false;
        CancelWaitableTimer(timer.SafeWaitHandle);
    }

    private void ScheduleTick()
    {
        if (Interlocked.Exchange(ref tickPending, 1) == 0 && !dispatcher.TryEnqueue(dispatchTick))
            Volatile.Write(ref tickPending, 0);
    }

    public void Dispose()
    {
        Stop();
        registration.Unregister(null);
        timer.Dispose();
    }

    private sealed class TimerHandle : WaitHandle
    {
        public TimerHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle handle, in long dueTime, int period,
        nint completion, nint argument, [MarshalAs(UnmanagedType.Bool)] bool resume);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelWaitableTimer(SafeWaitHandle handle);
}
