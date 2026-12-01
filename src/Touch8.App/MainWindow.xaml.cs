using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Touch8.Core;
using Touch8.Windows;
using Windows.UI.ViewManagement;

namespace Touch8.App;

public sealed partial class MainWindow : Window
{
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(15);
    private static readonly TimeSpan MediaTapFeedbackDuration = TimeSpan.FromMilliseconds(120);
    private const float PlaybackTapSlop = 10;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly BarRenderer renderer = new();
    private readonly BackgroundAnimation backgroundAnimation = new();
    private readonly PlaybackProgressAnimation progressAnimation = new();
    private readonly VolumeGesture volumeGesture = new();
    private readonly UISettings uiSettings = new();
    private readonly Dictionary<BarSlot, Button> targets = [];
    private readonly Dictionary<MediaCommand, Button> mediaTargets = [];
    private readonly LyricPlayback lyrics = new();
    private readonly List<LyricSourceSetting> lyricSources;
    private readonly DispatcherQueueTimer timer;
    private AnimationTimer? animationTimer;
    private readonly T1TouchBar touchBar;
    private readonly DisplayIdleWatchdog displayWatchdog;
    private BarLayout layout;
    private BarBackground background;
    private int screenOffSeconds;
    private SystemVolume? audio;
    private VolumeState volume;
    private bool volumeAvailable;
    private bool closed;
    private TimeSpan nextVolumePoll;
    private BarFrame? lastFrame;
    private BarFrame? previewFrame;
    private XamlRoot? previewRoot;
    private SKBitmap? previewBitmap;
    private Stream? previewPixels;
    private bool previewAnimating;
    private Pointer? activePointer;
    private bool displayConnected;
    private bool physicalTouchActive;
    private bool wakeTouchActive;
    private MediaCommand? physicalMediaCommand;
    private TimeSpan physicalMediaHighlightUntil;
    private float pointerX;
    private float pointerY;
    private float? pointerPressure;
    private BarSlot? progressSlot;
    private PlaybackSnapshot? progressSong;
    private PlaybackContact? progressContact;
    private PlaybackSeek? pendingSeek;
    private (BarSlot Slot, TimeSpan Until)? nowPlayingTapFeedback;

    public MainWindow()
    {
        (layout, background, lyricSources, lyrics.SweepLineOnlyLyrics, screenOffSeconds) = LayoutSettings.Load();
        InitializeComponent();
        BackgroundOptions.SelectedIndex = (int)background;
        LineLyricSweep.IsOn = lyrics.SweepLineOnlyLyrics;
        ScreenOffTimeout.Minimum = 0;
        ScreenOffTimeout.Maximum = LayoutSettings.MaxScreenOffSeconds;
        ScreenOffTimeout.Value = screenOffSeconds;
        InitializeLyricSources();
        if (AppWindowTitleBar.IsCustomizationSupported())
            AppWindow.TitleBar.PreferredTheme = TitleBarTheme.Dark;
        AppWindow.Resize(new(1040, 565));
        CreateSlotTargets();
        CreateMediaTargets();
        var queue = DispatcherQueue;
        touchBar = new(
            (connected, text) => queue.TryEnqueue(() => UpdateHardwareStatus(DisplayStatus, "T1 显示", connected, text)),
            (connected, text) => queue.TryEnqueue(() => UpdateHardwareStatus(TouchStatus, "T1 触摸", connected, text)),
            touch => queue.TryEnqueue(() => HandleHardwareTouch(touch)));
        timer = DispatcherQueue.CreateTimer();
        timer.Interval = FrameInterval;
        timer.Tick += (_, _) => RenderFrame();
        animationTimer = AnimationTimer.TryCreate(queue, RenderFrame);
        displayWatchdog = new(queue, () => physicalTouchActive || wakeTouchActive || activePointer is not null,
            touchBar.SetDisplaySleeping);
        displayWatchdog.SetTimeout(TimeSpan.FromSeconds(screenOffSeconds));
        BackgroundOptions.SelectionChanged += BackgroundChanged;
        LineLyricSweep.Toggled += LineLyricSweepChanged;
        ScreenOffTimeout.ValueChanged += ScreenOffTimeoutChanged;
        timer.Start();
        Closed += OnClosed;
        _ = lyrics.PollAsync(displayWatchdog.ResetActivity);
        RenderFrame();
    }

    private bool Editing => EditMode.IsChecked == true;

    private void RenderFrame()
    {
        if (closed)
            return;

        Tick();
        if (lastFrame is { } frame)
        {
            touchBar.Show(frame);
            bool lyricSweep = lyrics.HasMovingLyrics && frame.Lyrics.Current is { HighlightWholeLine: false };
            SetHardwareAnimation(displayConnected && !displayWatchdog.IsSleeping && (frame.BackgroundFade is not null ||
                frame.VolumePanel is { Progress: < 1 } ||
                frame.PlaybackProgress is { Animating: true } ||
                (HasLyrics && (lyricSweep || frame.Lyrics.Previous is not null))));
        }
    }

    private void Tick()
    {
        var elapsed = clock.Elapsed;
        if (!physicalTouchActive && elapsed >= physicalMediaHighlightUntil)
            physicalMediaCommand = null;

        if ((activePointer is not null || physicalTouchActive) && progressContact is null)
            ApplyVolume(volumeGesture.Move(pointerX, pointerY, pointerPressure, elapsed));
        else if (activePointer is null && !physicalTouchActive && elapsed >= nextVolumePoll)
        {
            ReadVolume();
            nextVolumePoll = elapsed + TimeSpan.FromMilliseconds(400);
        }

        var time = DateTimeOffset.Now;
        var minute = time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMinute));
        bool animate = uiSettings.AnimationsEnabled;
        var nowPlaying = lyrics.NowPlaying;
        var backgroundFade = backgroundAnimation.Update(background, nowPlaying, elapsed, !animate);
        BarSlot? pressedNowPlaying = progressContact is { Track: null } contact &&
            contact.Song.IsSameTrack(lyrics.CurrentPlayback) && IsPlaybackTap(contact)
            ? contact.Slot
            : nowPlayingTapFeedback is { } feedback && elapsed < feedback.Until ? feedback.Slot : null;
        var frame = new BarFrame(layout, minute, volume.Level, volume.Muted, volumeGesture.Frame(elapsed, animate),
            lyrics.Frame(elapsed, !animate), Editing, nowPlaying, lyrics.MediaControls,
            volumeGesture.PressedSlot, physicalMediaCommand, background, backgroundFade,
            progressAnimation.Update(PlaybackProgress(), elapsed, animate), pressedNowPlaying);
        if (lastFrame != frame)
        {
            if (lastFrame is not { } previous || previous.Layout != frame.Layout ||
                previous.MediaControls != frame.MediaControls || previous.Editing != frame.Editing ||
                previous.VolumePanel?.Slot != frame.VolumePanel?.Slot ||
                previous.PlaybackProgress?.Expansion != frame.PlaybackProgress?.Expansion)
                UpdateMediaTargets(frame.MediaControls, frame.VolumePanel, frame.PlaybackProgress?.Expansion ?? 0);

            lastFrame = frame;
            SetPreviewAnimating(frame.BackgroundFade is not null || (frame.Lyrics.Previous is not null && HasLyrics));
            if (!previewAnimating)
                UpdatePreview(frame);
        }

        string volumeText = volumeAvailable
            ? $"系统音量 {MathF.Round(volume.Level * 100):0}%{(volume.Muted ? " · 已静音" : string.Empty)}"
            : "未找到默认音频输出";
        if (VolumeStatus.Text != volumeText)
            VolumeStatus.Text = volumeText;
        if (LyricsStatus.Text != lyrics.Status)
            LyricsStatus.Text = lyrics.Status;
    }

    private bool HasLyrics => BarLayout.Slots.Any(slot => layout[slot] == BarComponent.Lyrics);

    private void SetHardwareAnimation(bool animate)
    {
        if (animationTimer is null || animate == animationTimer.IsRunning)
            return;

        if (!animate)
        {
            animationTimer.Stop();
            timer.Start();
        }
        else if (animationTimer.Start())
        {
            timer.Stop();
        }
        else
        {
            animationTimer.Dispose();
            animationTimer = null;
        }
    }

    private void SetPreviewAnimating(bool animate)
    {
        if (previewAnimating == animate)
            return;

        previewAnimating = animate;
        if (animate)
            CompositionTarget.Rendering += RenderPreview;
        else
            CompositionTarget.Rendering -= RenderPreview;
    }

    private void RenderPreview(object? sender, object args)
    {
        if (lastFrame is not { } frame)
            return;

        var elapsed = clock.Elapsed;
        bool reduceMotion = !uiSettings.AnimationsEnabled;
        var lyric = lyrics.Frame(elapsed, reduceMotion);
        var backgroundFade = reduceMotion ? null : backgroundAnimation.Frame(elapsed);
        UpdatePreview(frame with { Lyrics = lyric, BackgroundFade = backgroundFade });
    }

    private void UpdatePreview(BarFrame frame)
    {
        if (closed || previewRoot is null)
            return;

        double scale = previewRoot.RasterizationScale;
        int width = (int)Math.Round(PreviewStage.ActualWidth * scale);
        int height = (int)Math.Round(PreviewStage.ActualHeight * scale);
        if (width <= 0 || height <= 0)
            return;

        if (previewBitmap is not { } bitmap || bitmap.Width != width || bitmap.Height != height)
        {
            var image = new WriteableBitmap(width, height);
            previewPixels?.Dispose();
            previewBitmap?.Dispose();
            previewPixels = image.PixelBuffer.AsStream();
            previewBitmap = bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            PreviewImage.Source = image;
        }
        else if (previewFrame == frame)
        {
            return;
        }

        using (var canvas = new SKCanvas(bitmap))
            renderer.Draw(canvas, new SKSizeI(width, height), frame);

        if (previewPixels is { } pixels && PreviewImage.Source is WriteableBitmap source)
        {
            pixels.Position = 0;
            pixels.Write(bitmap.GetPixelSpan());
            source.Invalidate();
        }
        previewFrame = frame;
    }

    private void CreateMediaTargets()
    {
        foreach (var command in Enum.GetValues<MediaCommand>())
        {
            var button = new Button { Style = (Style)Application.Current.Resources["HitTargetStyle"] };
            button.Click += async (_, _) =>
            {
                displayWatchdog.ResetActivity();
                await lyrics.SendMediaCommandAsync(command);
            };
            MediaTargets.Children.Add(button);
            mediaTargets.Add(command, button);
        }
    }

    private void PreviewLoaded(object sender, RoutedEventArgs args)
    {
        if (previewRoot is not null)
            previewRoot.Changed -= PreviewRootChanged;
        previewRoot = PreviewStage.XamlRoot;
        previewRoot.Changed += PreviewRootChanged;
        RefreshPreview();
    }

    private void PreviewRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => RefreshPreview();

    private void RefreshPreview()
    {
        if ((previewFrame ?? lastFrame) is { } frame)
            UpdatePreview(frame);
    }

    private void CreateSlotTargets()
    {
        foreach (var slot in BarLayout.Slots)
        {
            var button = new Button { Style = (Style)Application.Current.Resources["HitTargetStyle"] };
            button.Click += (_, _) => ShowSlotMenu(slot, button);
            SlotTargets.Children.Add(button);
            targets.Add(slot, button);
        }

        UpdateSlotLabels();
        ArrangeSlotTargets();
        UpdateMediaTargets(lyrics.MediaControls, lastFrame?.VolumePanel, lastFrame?.PlaybackProgress?.Expansion ?? 0);
    }

    private void PreviewSizeChanged(object sender, SizeChangedEventArgs args)
    {
        var height = Math.Clamp(args.NewSize.Width * BarGeometry.Height / BarGeometry.Width, 24, 30);
        if (Math.Abs(PreviewStage.Height - height) > 0.25)
            PreviewStage.Height = height;

        ArrangeSlotTargets();
        UpdateMediaTargets(lyrics.MediaControls, lastFrame?.VolumePanel, lastFrame?.PlaybackProgress?.Expansion ?? 0);
        RefreshPreview();
    }

    private void ArrangeSlotTargets()
    {
        var scaleX = PreviewStage.ActualWidth / BarGeometry.Width;
        var scaleY = PreviewStage.ActualHeight / BarGeometry.Height;
        foreach (var (slot, button) in targets)
        {
            var bounds = BarGeometry.Bounds(layout, slot, editing: true);
            PositionTarget(button, bounds, scaleX, scaleY);
        }
    }

    private void UpdateMediaTargets(MediaControlsState controls, VolumePanel? volumePanel, float playbackExpansion)
    {
        var slot = BarLayout.Slots.FirstOrDefault(slot => layout[slot] == BarComponent.MediaControls);
        if (Editing || layout[slot] != BarComponent.MediaControls)
        {
            MediaTargets.Visibility = Visibility.Collapsed;
            return;
        }

        MediaTargets.Visibility = Visibility.Visible;
        var group = BarGeometry.MediaControlsBounds(layout, slot, playbackExpansion);
        SKRect? slider = volumePanel is { } panel ? BarGeometry.SliderBounds(layout, panel.Slot) : null;
        var scaleX = PreviewStage.ActualWidth / BarGeometry.Width;
        var scaleY = PreviewStage.ActualHeight / BarGeometry.Height;
        foreach (var (command, button) in mediaTargets)
        {
            var key = BarGeometry.MediaKeyBounds(group, command);
            PositionTarget(button, key, scaleX, scaleY);
            bool covered = IsCovered(key, slider);
            button.Visibility = covered ? Visibility.Collapsed : Visibility.Visible;
            button.IsEnabled = controls.IsEnabled(command);
            string label = command switch
            {
                MediaCommand.Previous => "上一首",
                MediaCommand.PlayPause => controls.Playing ? "暂停" : "播放",
                MediaCommand.Next => "下一首",
                _ => throw new ArgumentOutOfRangeException(nameof(command))
            };
            if (AutomationProperties.GetName(button) != label)
            {
                AutomationProperties.SetName(button, label);
                ToolTipService.SetToolTip(button, label);
            }
        }
    }

    private static bool IsCovered(SKRect key, SKRect? slider) =>
        slider is { } bounds && key.Left < bounds.Right && key.Right > bounds.Left;

    private static void PositionTarget(Button button, SKRect bounds, double scaleX, double scaleY)
    {
        Canvas.SetLeft(button, bounds.Left * scaleX);
        Canvas.SetTop(button, bounds.Top * scaleY);
        button.Width = bounds.Width * scaleX;
        button.Height = bounds.Height * scaleY;
    }

    private void UpdateSlotLabels()
    {
        foreach (var (slot, button) in targets)
        {
            string label = $"{SlotName(slot)} · {ComponentName(layout[slot])}";
            AutomationProperties.SetName(button, label);
            ToolTipService.SetToolTip(button, label);
        }
    }

    private void ShowSlotMenu(BarSlot slot, Button target)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Bottom };
        foreach (var component in Enum.GetValues<BarComponent>())
        {
            var item = new MenuFlyoutItem { Text = ComponentName(component), IsEnabled = layout[slot] != component };
            if (component != BarComponent.Empty)
            {
                var existingSlot = BarLayout.Slots.FirstOrDefault(candidate => layout[candidate] == component, slot);
                if (existingSlot != slot)
                    item.Text += $" · 从{SlotName(existingSlot)}移到这里";
            }

            item.Click += (_, _) => ReplaceSlot(slot, component);
            menu.Items.Add(item);
        }

        menu.ShowAt(target);
    }

    private void ReplaceSlot(BarSlot slot, BarComponent component)
    {
        var next = layout.With(slot, component);
        if (component != BarComponent.Empty)
        {
            var existingSlot = BarLayout.Slots.FirstOrDefault(candidate => layout[candidate] == component, slot);
            if (existingSlot != slot)
                next = next.With(existingSlot, layout[slot]);
        }

        ApplyLayout(next);
    }

    private void ApplyLayout(BarLayout next)
    {
        layout = next;
        CancelHardwareTouch();
        progressContact = null;
        nowPlayingTapFeedback = null;
        ClosePlaybackProgress(immediate: true);
        volumeGesture.Cancel(clock.Elapsed, animate: false);
        UpdateSlotLabels();
        ArrangeSlotTargets();
        SaveSettings("无法保存布局。");
        Tick();
    }

    private void BackgroundChanged(object sender, SelectionChangedEventArgs args)
    {
        var next = (BarBackground)BackgroundOptions.SelectedIndex;
        if (next == background || !Enum.IsDefined(next))
            return;

        background = next;
        SaveSettings("无法保存背景选项。");
        RenderFrame();
    }

    private void InitializeLyricSources()
    {
        foreach (var setting in lyricSources)
        {
            var checkBox = new CheckBox
            {
                Content = setting.Source.DisplayName(),
                IsChecked = setting.Enabled,
                Tag = setting.Source
            };
            checkBox.Click += LyricSourceEnabledChanged;
            LyricSourceList.Items.Add(checkBox);
        }

        ApplyLyricSources();
    }

    private void LyricSourceEnabledChanged(object sender, RoutedEventArgs args)
    {
        if (sender is not CheckBox { Tag: LyricSource source } checkBox)
            return;

        int index = lyricSources.FindIndex(setting => setting.Source == source);
        lyricSources[index] = new(source, checkBox.IsChecked == true);
        LyricSourceList.SelectedIndex = index;
        LyricSourcesChanged();
    }

    private void LyricSourceSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        int index = LyricSourceList.SelectedIndex;
        MoveLyricSourceUp.IsEnabled = index > 0;
        MoveLyricSourceDown.IsEnabled = index >= 0 && index < lyricSources.Count - 1;
    }

    private void MoveLyricSourceUpClicked(object sender, RoutedEventArgs args) => MoveLyricSource(-1);

    private void MoveLyricSourceDownClicked(object sender, RoutedEventArgs args) => MoveLyricSource(1);

    private void MoveLyricSource(int offset)
    {
        int index = LyricSourceList.SelectedIndex;
        int destination = index + offset;
        if (index < 0 || destination < 0 || destination >= lyricSources.Count)
            return;

        var setting = lyricSources[index];
        lyricSources.RemoveAt(index);
        lyricSources.Insert(destination, setting);
        var row = LyricSourceList.Items[index];
        LyricSourceList.Items.RemoveAt(index);
        LyricSourceList.Items.Insert(destination, row);
        LyricSourceList.SelectedIndex = destination;
        LyricSourcesChanged();
    }

    private void ApplyLyricSources() =>
        lyrics.SetSources(lyricSources.Where(setting => setting.Enabled).Select(setting => setting.Source));

    private void LyricSourcesChanged()
    {
        ApplyLyricSources();
        SaveSettings("无法保存歌词源设置。", LyricSettingsNotice);
        RenderFrame();
    }

    private void LineLyricSweepChanged(object sender, RoutedEventArgs args)
    {
        lyrics.SweepLineOnlyLyrics = LineLyricSweep.IsOn;
        SaveSettings("无法保存强制逐行歌词扫色设置。", LyricSettingsNotice);
        RenderFrame();
    }

    private void ScreenOffTimeoutChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (closed)
            return;

        var seconds = double.IsFinite(args.NewValue)
            ? (int)Math.Round(Math.Clamp(args.NewValue, 0, LayoutSettings.MaxScreenOffSeconds))
            : screenOffSeconds;
        bool changed = seconds != screenOffSeconds;
        screenOffSeconds = seconds;
        if (sender.Value != seconds)
            sender.Value = seconds;
        if (!changed)
            return;

        displayWatchdog.SetTimeout(TimeSpan.FromSeconds(seconds));
        SaveSettings("无法保存自动息屏时间。");
    }

    private void PagePointerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (FocusManager.GetFocusedElement(PageRoot.XamlRoot) is not DependencyObject focused ||
            !IsWithin(focused, ScreenOffTimeout) ||
            args.OriginalSource is DependencyObject source && IsWithin(source, ScreenOffTimeout))
            return;

        PageRoot.Focus(FocusState.Pointer);
    }

    private static bool IsWithin(DependencyObject element, DependencyObject ancestor)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current == ancestor)
                return true;
        }

        return false;
    }

    private void SaveSettings(string failureMessage, InfoBar? notice = null)
    {
        notice ??= SettingsNotice;
        try
        {
            LayoutSettings.Save(layout, background, lyricSources, lyrics.SweepLineOnlyLyrics, screenOffSeconds);
            SettingsNotice.IsOpen = false;
            SettingsNotice.Visibility = Visibility.Collapsed;
            LyricSettingsNotice.IsOpen = false;
            LyricSettingsNotice.Visibility = Visibility.Collapsed;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            notice.Message = failureMessage;
            notice.Visibility = Visibility.Visible;
            notice.IsOpen = true;
        }
    }

    private void ResetLayoutClicked(object sender, RoutedEventArgs args) => ApplyLayout(BarLayout.Default);

    private void EditModeClicked(object sender, RoutedEventArgs args)
    {
        if (!physicalTouchActive)
        {
            volumeGesture.Cancel(clock.Elapsed, animate: false);
            progressContact = null;
            nowPlayingTapFeedback = null;
            ClosePlaybackProgress(immediate: true);
        }
        SlotTargets.Visibility = Editing ? Visibility.Visible : Visibility.Collapsed;
        PlaySurface.Visibility = Editing ? Visibility.Collapsed : Visibility.Visible;
        ModeHelp.Text = Editing
            ? "点击预览中的位置，添加、移动或移除组件。"
            : "点按封面或歌曲信息调节进度，按住音量键再左右拖动。";
        Tick();
    }

    private void PreviewPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(PlaySurface);
        if (activePointer is not null || physicalTouchActive || wakeTouchActive || !point.IsInContact ||
            (point.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed))
            return;

        UpdatePointer(point);
        if (PlaySurface.CapturePointer(args.Pointer))
        {
            activePointer = args.Pointer;
            displayWatchdog.ResetActivity();
            PressPlaybackSurface();
            Tick();
            args.Handled = true;
        }
    }

    private void PreviewPointerMoved(object sender, PointerRoutedEventArgs args)
    {
        if (activePointer?.PointerId != args.Pointer.PointerId)
            return;

        UpdatePointer(args.GetCurrentPoint(PlaySurface));
        Tick();
        args.Handled = true;
    }

    private void PreviewPointerReleased(object sender, PointerRoutedEventArgs args)
    {
        if (activePointer?.PointerId != args.Pointer.PointerId)
            return;

        displayWatchdog.ResetActivity();
        UpdatePointer(args.GetCurrentPoint(PlaySurface));
        ReleasePlaybackSurface();
        activePointer = null;
        PlaySurface.ReleasePointerCapture(args.Pointer);
        Tick();
        args.Handled = true;
    }

    private void PreviewPointerCanceled(object sender, PointerRoutedEventArgs args)
    {
        if (activePointer?.PointerId != args.Pointer.PointerId)
            return;

        activePointer = null;
        progressContact = null;
        volumeGesture.Cancel(clock.Elapsed);
        Tick();
    }

    private void UpdatePointer(PointerPoint point)
    {
        pointerX = (float)(point.Position.X * BarGeometry.Width / Math.Max(1, PlaySurface.ActualWidth));
        pointerY = (float)(point.Position.Y * BarGeometry.Height / Math.Max(1, PlaySurface.ActualHeight));
        pointerPressure = point.IsInContact && point.PointerDeviceType != PointerDeviceType.Mouse
            ? point.Properties.Pressure : null;
    }

    private void PressPlaybackSurface()
    {
        var slot = BarGeometry.HitTest(layout, pointerX, pointerY);
        bool onVolumePanel = volumeGesture.Panel is { } panel &&
            BarGeometry.SliderBounds(layout, panel.Slot).Contains(pointerX, pointerY);
        if (!onVolumePanel && PressPlaybackProgress(slot))
            return;

        BarSlot? volumeSlot = slot is { } hit && layout[hit] == BarComponent.Volume ? hit : null;
        ApplyVolume(volumeGesture.Press(layout, volumeSlot, pointerX, pointerY, pointerPressure, volume.Level,
            clock.Elapsed));
    }

    private bool PressPlaybackProgress(BarSlot? hit)
    {
        nowPlayingTapFeedback = null;
        var current = lyrics.CurrentPlayback;
        var nowPlaying = lastFrame?.NowPlaying;
        BarSlot? songSlot = hit is { } slot && layout[slot] == BarComponent.NowPlaying ? slot : null;
        if (progressSlot is { } open && current is not null && progressSong?.IsSameTrack(current) == true)
        {
            float expansion = lastFrame?.PlaybackProgress?.Expansion ?? 0;
            var (_, panel) = renderer.PlaybackProgressBounds(layout, open, nowPlaying);
            var reveal = BarGeometry.PlaybackProgressReveal(panel, expansion);
            if (reveal.Contains(pointerX, pointerY))
            {
                if (current.CanSeek)
                    progressContact = new(current, open, pointerX, pointerY, BarGeometry.PlaybackProgressTrack(panel));
                return true;
            }
        }

        if (songSlot is { } selected && current is not null &&
            renderer.PlaybackProgressBounds(layout, selected, nowPlaying).Song.Contains(pointerX, pointerY))
        {
            volumeGesture.Cancel(clock.Elapsed, animate: false);
            progressContact = new(current, selected, pointerX, pointerY, null);
            return true;
        }

        ClosePlaybackProgress();
        return false;
    }

    private void ReleasePlaybackSurface()
    {
        if (progressContact is { } contact)
        {
            progressContact = null;
            if (lyrics.CurrentPlayback is not { } current || !contact.Song.IsSameTrack(current))
                return;

            if (contact.Track is { } track)
            {
                if (progressSlot == contact.Slot && current.CanSeek)
                    _ = SeekPlaybackAsync(current, PositionOnTrack(track, current));
            }
            else if (IsPlaybackTap(contact))
            {
                nowPlayingTapFeedback = (contact.Slot, clock.Elapsed + MediaTapFeedbackDuration);
                if (progressSlot == contact.Slot)
                    ClosePlaybackProgress();
                else
                {
                    progressSlot = contact.Slot;
                    progressSong = contact.Song;
                }
            }

            return;
        }

        var elapsed = clock.Elapsed;
        ApplyVolume(volumeGesture.Move(pointerX, pointerY, pointerPressure, elapsed));
        volumeGesture.Release(pointerX, pointerY, elapsed);
    }

    private bool IsPlaybackTap(PlaybackContact contact) =>
        Math.Abs(pointerX - contact.X) <= PlaybackTapSlop && Math.Abs(pointerY - contact.Y) <= PlaybackTapSlop;

    private PlaybackProgressFrame? PlaybackProgress()
    {
        if (progressSlot is not { } slot)
            return null;

        if (lyrics.CurrentPlayback is not { } current || progressSong?.IsSameTrack(current) != true)
        {
            ClosePlaybackProgress();
            return null;
        }

        var track = current.CanSeek ? progressContact?.Track : null;
        var duration = current.Track.Duration;
        var position = track is { } dragging ? PositionOnTrack(dragging, current)
            : pendingSeek?.Position ?? lyrics.Position;
        return new(slot, position, duration, current.CanSeek, track is not null ? pointerX : null);
    }

    private TimeSpan PositionOnTrack(SKRect track, PlaybackSnapshot song) =>
        song.ClampSeekPosition(song.Track.Duration * Math.Clamp((pointerX - track.Left) / track.Width, 0, 1));

    private async Task SeekPlaybackAsync(PlaybackSnapshot song, TimeSpan position)
    {
        var seek = new PlaybackSeek(position);
        pendingSeek = seek;
        try
        {
            await lyrics.SeekAsync(song, position);
        }
        finally
        {
            if (ReferenceEquals(pendingSeek, seek))
                pendingSeek = null;
        }
    }

    private void ClosePlaybackProgress(bool immediate = false)
    {
        progressSlot = null;
        progressSong = null;
        pendingSeek = null;
        if (immediate)
            progressAnimation.Reset();
    }

    private void UpdateHardwareStatus(TextBlock target, string label, bool connected, string text)
    {
        if (closed)
            return;

        string value = $"{label} · {text}";
        if (target.Text != value)
            target.Text = value;
        if (target == DisplayStatus)
            displayConnected = connected;
        if (!connected)
            CancelHardwareTouch();
    }

    private void CancelHardwareTouch()
    {
        physicalMediaCommand = null;
        wakeTouchActive = false;
        if (!physicalTouchActive)
            return;

        physicalTouchActive = false;
        progressContact = null;
        volumeGesture.Cancel(clock.Elapsed);
    }

    private void HandleHardwareTouch(TouchBarTouch touch)
    {
        if (closed || !displayConnected || activePointer is not null)
            return;

        if (touch.Phase != TouchBarTouchPhase.Pressed && !physicalTouchActive && !wakeTouchActive)
            return;

        bool wasSleeping = displayWatchdog.IsSleeping;
        displayWatchdog.ResetActivity();
        if (wasSleeping || wakeTouchActive)
        {
            wakeTouchActive = touch.Phase != TouchBarTouchPhase.Released;
            return;
        }

        pointerX = touch.X;
        pointerY = touch.Y;
        pointerPressure = null;
        var mediaKey = HardwareMediaKey(touch.X, touch.Y);
        MediaCommand? activatedCommand = null;
        switch (touch.Phase)
        {
            case TouchBarTouchPhase.Pressed:
                physicalTouchActive = true;
                physicalMediaCommand = mediaKey;
                if (physicalMediaCommand is null)
                    PressPlaybackSurface();
                break;
            case TouchBarTouchPhase.Moved:
                if (physicalMediaCommand != mediaKey)
                    physicalMediaCommand = null;
                break;
            case TouchBarTouchPhase.Released:
                if (physicalMediaCommand is { } command && command == mediaKey)
                {
                    physicalMediaHighlightUntil = clock.Elapsed + MediaTapFeedbackDuration;
                    activatedCommand = command;
                }
                else
                {
                    physicalMediaCommand = null;
                    ReleasePlaybackSurface();
                }

                physicalTouchActive = false;
                break;
        }

        RenderFrame();
        if (activatedCommand is { } activated)
            _ = lyrics.SendMediaCommandAsync(activated);
    }

    private MediaCommand? HardwareMediaKey(float x, float y)
    {
        var slot = BarLayout.Slots.FirstOrDefault(slot => layout[slot] == BarComponent.MediaControls);
        if (layout[slot] != BarComponent.MediaControls)
            return null;

        var group = BarGeometry.MediaControlsBounds(layout, slot, lastFrame?.PlaybackProgress?.Expansion ?? 0);
        SKRect? slider = lastFrame?.VolumePanel is { } panel ? BarGeometry.SliderBounds(layout, panel.Slot) : null;
        foreach (var command in mediaTargets.Keys)
        {
            var key = BarGeometry.MediaKeyBounds(group, command);
            if (key.Contains(x, y) && !IsCovered(key, slider) && lyrics.MediaControls.IsEnabled(command))
                return command;
        }

        return null;
    }

    private void ReadVolume()
    {
        try
        {
            audio ??= new SystemVolume();
            volume = audio.Read();
            volumeAvailable = true;
        }
        catch (COMException)
        {
            volumeAvailable = false;
        }
    }

    private void ApplyVolume(float? level)
    {
        if (!volumeAvailable || level is null || Math.Abs(level.Value - volume.Level) < 0.001f)
            return;

        try
        {
            audio!.Set(level.Value);
            volume = new(level.Value, level.Value == 0 && volume.Muted);
        }
        catch (COMException)
        {
            volumeAvailable = false;
        }
    }

    private async void OnClosed(object sender, WindowEventArgs args)
    {
        closed = true;
        timer.Stop();
        displayWatchdog.Dispose();
        animationTimer?.Dispose();
        SetPreviewAnimating(false);
        if (previewRoot is not null)
            previewRoot.Changed -= PreviewRootChanged;
        previewPixels?.Dispose();
        previewBitmap?.Dispose();
        lyrics.Dispose();
        audio?.Dispose();
        renderer.Dispose();
        await touchBar.DisposeAsync();
    }

    private static string SlotName(BarSlot slot) => slot switch
    {
        BarSlot.Left => "左侧",
        BarSlot.LeftSecondary => "左侧第二格",
        BarSlot.Center => "中央",
        BarSlot.Media => "右侧媒体区",
        BarSlot.Controls => "右侧控制区",
        BarSlot.Right => "最右侧",
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    private static string ComponentName(BarComponent component) => component switch
    {
        BarComponent.Empty => "留空",
        BarComponent.Lyrics => "歌词",
        BarComponent.Volume => "音量",
        BarComponent.Clock => "时钟",
        BarComponent.NowPlaying => "正在播放",
        BarComponent.MediaControls => "媒体控制",
        _ => throw new ArgumentOutOfRangeException(nameof(component))
    };

    private sealed record PlaybackContact(PlaybackSnapshot Song, BarSlot Slot, float X, float Y, SKRect? Track);
    private sealed record PlaybackSeek(TimeSpan Position);
}
