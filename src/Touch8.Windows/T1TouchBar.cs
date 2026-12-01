using System.ComponentModel;
using System.Diagnostics;
using Touch8.Core;

namespace Touch8.Windows;

public sealed class T1TouchBar : IAsyncDisposable
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BrightnessTransitionDuration = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan BrightnessAnimationInterval = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan HalfBrightnessPause = TimeSpan.FromMilliseconds(700);
    private const float PreSleepBrightness = 0.5f;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim frameAvailable = new(0, 1);
    private readonly Task displayWorker;
    private readonly Task touchWorker;
    private FrameSnapshot? latest;
    private int framePending;
    private bool displaySleeping;

    public T1TouchBar(Action<bool, string> displayStatus, Action<bool, string> touchStatus,
        Action<TouchBarTouch> touch)
    {
        displayWorker = Task.Run(() => RunDisplayAsync(displayStatus, stop.Token));
        touchWorker = Task.Run(() => RunTouchAsync(touchStatus, touch, stop.Token));
    }

    public void Show(BarFrame frame)
    {
        var displayFrame = frame with { Editing = false };
        if (Volatile.Read(ref latest)?.Frame == displayFrame)
            return;

        Volatile.Write(ref latest, new(displayFrame));
        if (!Volatile.Read(ref displaySleeping))
            SignalDisplay();
    }

    public void SetDisplaySleeping(bool sleeping)
    {
        Volatile.Write(ref displaySleeping, sleeping);
        SignalDisplay();
    }

    private void SignalDisplay()
    {
        if (Interlocked.Exchange(ref framePending, 1) == 0)
            frameAvailable.Release();
    }

    private async Task RunDisplayAsync(Action<bool, string> status, CancellationToken token)
    {
        await RunWithReconnectAsync(status, async () =>
        {
            string? path = T1Device.FindInterface(T1Device.DisplayInterface, @"\\?\USB#VID_05AC&PID_8600&MI_01");
            if (path is null)
            {
                status(false, "等待 T1 显示接口（需要 DFRDisplayUmdf 驱动）");
                return;
            }

            using var handle = T1Device.OpenDisplay(path);
            using var buffer = new T1FrameBuffer();
            BarFrame? rendered = null;
            long lastTransfer = 0;
            bool blanked = false;
            bool connected = false;
            bool fadingToSleep = false;
            bool transitionActive = false;
            bool waitingBeforeBlack = false;
            bool fadingToBlack = false;
            long transitionStarted = 0;
            long halfBrightnessStarted = 0;
            float transitionStartBrightness = 1;
            float brightness = 1;
            while (!token.IsCancellationRequested)
            {
                bool sleeping = Volatile.Read(ref displaySleeping);
                if (sleeping != fadingToSleep)
                {
                    fadingToSleep = sleeping;
                    transitionStartBrightness = brightness;
                    transitionStarted = Stopwatch.GetTimestamp();
                    transitionActive = true;
                    waitingBeforeBlack = false;
                    fadingToBlack = false;
                }

                if (sleeping && waitingBeforeBlack &&
                    Stopwatch.GetElapsedTime(halfBrightnessStarted) >= HalfBrightnessPause)
                {
                    waitingBeforeBlack = false;
                    fadingToBlack = true;
                    transitionStartBrightness = brightness;
                    transitionStarted = Stopwatch.GetTimestamp();
                    transitionActive = true;
                }

                if (transitionActive)
                {
                    double progress = Math.Clamp(
                        Stopwatch.GetElapsedTime(transitionStarted).TotalMilliseconds /
                        BrightnessTransitionDuration.TotalMilliseconds, 0, 1);
                    double easedProgress = progress * progress * (3 - 2 * progress);
                    float targetBrightness = fadingToBlack ? 0 : fadingToSleep ? PreSleepBrightness : 1;
                    brightness = transitionStartBrightness +
                        (targetBrightness - transitionStartBrightness) * (float)easedProgress;
                    if (progress >= 1)
                    {
                        brightness = targetBrightness;
                        transitionActive = false;
                        if (fadingToSleep && !fadingToBlack)
                        {
                            waitingBeforeBlack = true;
                            halfBrightnessStarted = Stopwatch.GetTimestamp();
                        }
                    }
                }

                if (sleeping && !transitionActive && !waitingBeforeBlack)
                {
                    if (!blanked)
                    {
                        T1Device.ClearDisplay(handle);
                        blanked = true;
                        rendered = null;
                    }
                }
                else if (Volatile.Read(ref latest) is { } snapshot)
                {
                    bool full = rendered is null || Stopwatch.GetElapsedTime(lastTransfer) >= RefreshInterval;
                    if (full || rendered != snapshot.Frame || transitionActive)
                    {
                        if (buffer.Send(handle, snapshot.Frame, full, brightness))
                            lastTransfer = Stopwatch.GetTimestamp();

                        rendered = snapshot.Frame;
                        blanked = false;
                    }
                }

                if (!connected && (blanked || rendered is not null))
                {
                    connected = true;
                    status(true, "已连接（2170 × 60）");
                }

                var waitInterval = transitionActive
                    ? BrightnessAnimationInterval
                    : waitingBeforeBlack
                        ? HalfBrightnessPause - Stopwatch.GetElapsedTime(halfBrightnessStarted)
                        : sleeping ? Timeout.InfiniteTimeSpan : RefreshInterval;
                if (waitInterval < TimeSpan.Zero)
                    waitInterval = TimeSpan.Zero;
                if (await frameAvailable.WaitAsync(waitInterval, token))
                    Volatile.Write(ref framePending, 0);
            }
        }, token);
    }

    private static async Task RunTouchAsync(Action<bool, string> status, Action<TouchBarTouch> touch,
        CancellationToken token)
    {
        await RunWithReconnectAsync(status, async () =>
        {
            string? path = T1Device.FindInterface(T1Device.HidInterface, @"\\?\HID#VID_05AC&PID_8600&MI_00");
            if (path is null)
            {
                status(false, "等待 T1 触摸接口");
                return;
            }

            using var handle = T1Device.OpenTouch(path);
            T1Device.ValidateTouchReport(handle);
            using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1, isAsync: true);
            var decoder = new T1TouchReports();
            var bytes = new byte[T1TouchReports.ReportLength];
            status(true, "已连接");
            while (true)
            {
                int length = await stream.ReadAsync(bytes.AsMemory(), token);
                if (length == 0)
                {
                    status(false, "T1 触摸接口已断开");
                    return;
                }

                if (decoder.Read(bytes.AsSpan(0, length)) is { } report)
                    touch(report);
            }
        }, token);
    }

    private static async Task RunWithReconnectAsync(Action<bool, string> status, Func<Task> connect,
        CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await connect();
                }
                catch (Exception exception) when (exception is Win32Exception or IOException or UnauthorizedAccessException)
                {
                    status(false, exception.Message);
                }

                await Task.Delay(RetryInterval, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try
        {
            await Task.WhenAll(displayWorker, touchWorker);
        }
        finally
        {
            frameAvailable.Dispose();
            stop.Dispose();
        }
    }

    private sealed record FrameSnapshot(BarFrame Frame);
}
