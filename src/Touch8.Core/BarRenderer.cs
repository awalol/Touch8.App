using System.Globalization;
using SkiaSharp;

namespace Touch8.Core;

public readonly record struct NowPlayingFrame(string Title, string Artist, ReadOnlyMemory<byte> Artwork,
    ArtworkPalette? Palette = null);

public enum BarBackground
{
    None,
    ArtworkColor,
    BlurredArtwork
}

public readonly record struct BarFrame(BarLayout Layout, DateTimeOffset Clock, float Volume, bool Muted,
    VolumePanel? VolumePanel, LyricFrame Lyrics, bool Editing = false, NowPlayingFrame? NowPlaying = null,
    MediaControlsState MediaControls = default, BarSlot? PressedVolumeSlot = null, MediaCommand? PressedMediaKey = null,
    BarBackground Background = BarBackground.None, BackgroundFade? BackgroundFade = null,
    PlaybackProgressFrame? PlaybackProgress = null, BarSlot? PressedNowPlayingSlot = null);

public sealed class BarRenderer : IDisposable
{
    private const float NowPlayingTextOffset = 33;
    private const float NowPlayingTextPadding = 4;
    private const float NowPlayingTitleSize = 12.5f;
    private const float NowPlayingArtistSize = 9.5f;
    private const float PlaybackTextGap = 6;
    private static readonly SKColor Background = new(0xff07080a);
    private static readonly SKColor Button = new(0xff24262b);
    private static readonly SKColor PressedButton = new(0xff485865);
    private static readonly SKColor TranslucentButton = new(0x36a9b3c2);
    private static readonly SKColor TranslucentPressedButton = new(0x709fc2d9);
    private static readonly SKColor White = new(0xfff2f3f7);
    private static readonly SKColor Secondary = new(0xff818894);
    private static readonly SKColor Accent = new(0xffb6edff);
    private static readonly SKColor ProgressRail = new(0xff303a47);
    private static readonly SKRect BarBounds = new(0, 0, BarGeometry.Width, BarGeometry.Height);
    private static readonly SKSamplingOptions LinearSampling = new(SKFilterMode.Linear);
    private static readonly MediaCommand[] MediaKeys = Enum.GetValues<MediaCommand>();

    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly SKTypeface uiTypeface = SKTypeface.FromFamilyName("Segoe UI",
        SKFontStyleWeight.Medium, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
    private readonly Dictionary<int, SKTypeface> fallbackFonts = [];
    private readonly SKFont textFont = new() { Edging = SKFontEdging.Antialias, Subpixel = true };
    private readonly Dictionary<ReadOnlyMemory<byte>, SKImage?> blurredArtwork = [];
    private ReadOnlyMemory<byte> artworkBytes;
    private SKImage? artwork;
    private ReadOnlyMemory<byte> backgroundCover;
    private ReadOnlyMemory<byte> outgoingBackgroundCover;
    private (string Title, string Artist, float Width)? measuredMetadata;
    private float measuredMetadataWidth;

    public void Draw(SKCanvas canvas, SKSizeI target, BarFrame frame)
    {
        if (target.Width <= 0 || target.Height <= 0)
            return;

        using var restore = new SKAutoCanvasRestore(canvas);
        canvas.Scale(target.Width / BarGeometry.Width, target.Height / BarGeometry.Height);
        UpdateArtwork(frame.NowPlaying?.Artwork ?? default);
        float backgroundTranslucency = DrawBackground(canvas, frame);
        var progress = frame.Editing ? null : frame.PlaybackProgress;
        float expansion = progress?.Expansion ?? 0;
        var layout = frame.Layout;
        var (progressSongBounds, progressBounds) = progress is { } playback
            ? PlaybackProgressBounds(layout, playback.Slot, frame.NowPlaying) : default;
        var reveal = BarGeometry.PlaybackProgressReveal(progressBounds, expansion);

        foreach (var slot in BarLayout.Slots)
        {
            var bounds = BarGeometry.Bounds(layout, slot, frame.Editing);
            float keyTranslucency = slot is BarSlot.Media or BarSlot.Controls or BarSlot.Right
                ? backgroundTranslucency : 0;
            switch (layout[slot])
            {
                case BarComponent.Volume:
                    DrawKeyBackground(canvas, bounds, !frame.Editing && frame.PressedVolumeSlot == slot, keyTranslucency);
                    Speaker(canvas, bounds.MidX, bounds.MidY, frame.Muted || frame.Volume == 0);
                    break;
                case BarComponent.Clock:
                    DrawKeyBackground(canvas, bounds, pressed: false, keyTranslucency);
                    Text(canvas, frame.Clock.ToString("HH:mm", CultureInfo.InvariantCulture),
                        bounds.MidX, bounds.MidY, 13, White);
                    break;
                case BarComponent.NowPlaying:
                    var songBounds = bounds;
                    if (!frame.Editing && frame.NowPlaying is not null)
                        songBounds = progress?.Slot == slot ? progressSongBounds
                            : PlaybackProgressBounds(layout, slot, frame.NowPlaying).Song;
                    if (!frame.Editing && frame.PressedNowPlayingSlot == slot)
                        DrawKeyBackground(canvas, songBounds, pressed: true, keyTranslucency);
                    DrawNowPlaying(canvas, songBounds, frame.NowPlaying);
                    break;
                case BarComponent.MediaControls:
                    break;
                case BarComponent.Lyrics:
                    float opacity = bounds.IntersectsWith(progressBounds) ? 1 - expansion : 1;
                    if (opacity > 0)
                    {
                        using var lyricLayer = new SKAutoCanvasRestore(canvas);
                        if (opacity < 1)
                        {
                            canvas.ClipRect(reveal, SKClipOperation.Difference);
                            canvas.SaveLayer(bounds, Color(Fade(SKColors.White, opacity)));
                        }
                        DrawLyrics(canvas, bounds, frame.Lyrics, frame.NowPlaying?.Palette);
                    }
                    break;
                case BarComponent.Empty when frame.Editing:
                    Text(canvas, "+", bounds.MidX, bounds.MidY, 14, Secondary);
                    break;
            }

            if (frame.Editing && layout[slot] != BarComponent.MediaControls)
                Rounded(canvas, bounds, 5, new SKColor(0xff59616f), outline: true);
        }

        foreach (var slot in BarLayout.Slots)
        {
            if (layout[slot] != BarComponent.MediaControls)
                continue;

            var bounds = BarGeometry.MediaControlsBounds(layout, slot, expansion);
            float translucency = slot is BarSlot.Media or BarSlot.Controls or BarSlot.Right
                ? backgroundTranslucency : 0;
            if (bounds.Left != BarGeometry.Bounds(layout, slot, frame.Editing).Left)
                translucency = backgroundTranslucency * expansion;
            DrawMediaControls(canvas, bounds, frame.MediaControls, frame.Editing ? null : frame.PressedMediaKey,
                translucency);
            if (frame.Editing)
                Rounded(canvas, bounds, 5, new SKColor(0xff59616f), outline: true);
        }

        if (progress is { Expansion: > 0 } open)
            DrawPlaybackProgress(canvas, progressBounds, reveal, open, frame.NowPlaying?.Palette,
                backgroundTranslucency);
        if (!frame.Editing && frame.VolumePanel is { Progress: > 0 } panel)
            DrawVolumePanel(canvas, frame, panel);
    }

    public (SKRect Song, SKRect Panel) PlaybackProgressBounds(BarLayout layout, BarSlot slot,
        NowPlayingFrame? nowPlaying)
    {
        var (song, panel) = BarGeometry.PlaybackProgressBounds(layout, slot);
        if (nowPlaying is not { } track)
            return (song, panel);

        float textLeft = song.Left + NowPlayingTextOffset;
        float width = panel.Left - PlaybackTextGap - NowPlayingTextPadding - textLeft;
        var metadata = (track.Title, track.Artist, width);
        if (measuredMetadata != metadata)
        {
            var title = FitMetadataLine(track.Title, width, NowPlayingTitleSize);
            measuredMetadataWidth = textFont.MeasureText(title);
            if (!string.IsNullOrWhiteSpace(track.Artist))
            {
                var artist = FitMetadataLine(track.Artist, width, NowPlayingArtistSize);
                measuredMetadataWidth = Math.Max(measuredMetadataWidth, textFont.MeasureText(artist));
            }

            measuredMetadata = metadata;
        }

        panel.Left = Math.Min(panel.Left, MathF.Ceiling(textLeft + measuredMetadataWidth) + PlaybackTextGap);
        song.Right = Math.Min(song.Right, panel.Left - PlaybackTextGap + NowPlayingTextPadding);
        return (song, panel);
    }

    private void DrawKeyBackground(SKCanvas canvas, SKRect bounds, bool pressed, float translucency)
    {
        var fill = pressed ? PressedButton : Button;
        var translucent = pressed ? TranslucentPressedButton : TranslucentButton;
        Rounded(canvas, bounds, 6, InterpolateColor(fill, translucent, translucency));
        if (pressed)
            Rounded(canvas, bounds, 6, Accent, outline: true);
    }

    private void DrawMediaControls(SKCanvas canvas, SKRect bounds, MediaControlsState controls, MediaCommand? pressedKey,
        float keyTranslucency)
    {
        foreach (var command in MediaKeys)
        {
            var key = BarGeometry.MediaKeyBounds(bounds, command);
            bool enabled = controls.IsEnabled(command);
            DrawKeyBackground(canvas, key, enabled && pressedKey == command, keyTranslucency);
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.Translate(key.MidX, key.MidY);
            var color = enabled ? White : Secondary;

            if (command == MediaCommand.PlayPause && controls.Playing)
            {
                Rounded(canvas, new(-4.5f, -5.5f, -1, 5.5f), 1, color);
                Rounded(canvas, new(1, -5.5f, 4.5f, 5.5f), 1, color);
                continue;
            }

            if (command == MediaCommand.Previous)
                canvas.Scale(-1, 1);

            bool skip = command != MediaCommand.PlayPause;
            float start = skip ? -5 : -4;
            using var triangle = new SKPath();
            triangle.MoveTo(start, -5.5f);
            triangle.LineTo(start + 9, 0);
            triangle.LineTo(start, 5.5f);
            triangle.Close();
            canvas.DrawPath(triangle, Color(color));

            if (skip)
                Rounded(canvas, new(4.5f, -5.5f, 6.5f, 5.5f), 0.7f, color);
        }
    }

    private void UpdateArtwork(ReadOnlyMemory<byte> bytes)
    {
        if (artworkBytes.Equals(bytes))
            return;

        artworkBytes = bytes;
        artwork?.Dispose();
        artwork = LoadArtwork(bytes);
    }

    private static SKImage? LoadArtwork(ReadOnlyMemory<byte> bytes)
    {
        using var bitmap = ArtworkPalette.DecodeArtwork(bytes.Span);
        if (bitmap is null)
            return null;

        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }

    private float DrawBackground(SKCanvas canvas, BarFrame frame)
    {
        var fade = frame.BackgroundFade;
        var current = fade?.Current ?? BackgroundArtwork.From(frame.Background, frame.NowPlaying);
        var previous = fade?.Previous ?? default;
        RetainBackgroundCovers(current.Cover, previous.Cover);
        var currentImage = GetBlurredArtwork(current.Cover);
        bool hasCurrentArtwork = current.Color.HasValue || currentImage is not null;
        if (fade is not { Progress: < 1 } running)
        {
            canvas.Clear(current.Color ?? Background);
            if (currentImage is not null)
                canvas.DrawImage(currentImage, BarBounds, LinearSampling);

            return hasCurrentArtwork ? 1 : 0;
        }

        var previousImage = GetBlurredArtwork(previous.Cover);
        bool hasPreviousArtwork = previous.Color.HasValue || previousImage is not null;
        canvas.Clear(previous.Color ?? Background);
        if (previousImage is not null)
            canvas.DrawImage(previousImage, BarBounds, LinearSampling);

        float progress = running.Progress;
        if (currentImage is not null)
            canvas.DrawImage(currentImage, BarBounds, LinearSampling, Color(Fade(SKColors.White, progress)));
        else
            canvas.DrawColor(Fade(current.Color ?? Background, progress), SKBlendMode.SrcOver);

        return (hasPreviousArtwork ? 1 - progress : 0) + (hasCurrentArtwork ? progress : 0);
    }

    private void RetainBackgroundCovers(ReadOnlyMemory<byte> current, ReadOnlyMemory<byte> previous)
    {
        ReleaseUnused(backgroundCover);
        ReleaseUnused(outgoingBackgroundCover);
        backgroundCover = current;
        outgoingBackgroundCover = previous;

        void ReleaseUnused(ReadOnlyMemory<byte> cover)
        {
            if (!cover.Equals(current) && !cover.Equals(previous) && blurredArtwork.Remove(cover, out var image))
                image?.Dispose();
        }
    }

    private SKImage? GetBlurredArtwork(ReadOnlyMemory<byte> cover)
    {
        if (cover.IsEmpty)
            return null;
        if (blurredArtwork.TryGetValue(cover, out var cached))
            return cached;

        bool isCurrentCover = artworkBytes.Equals(cover);
        using var otherArtwork = isCurrentCover ? null : LoadArtwork(cover);
        var source = isCurrentCover ? artwork : otherArtwork;
        var blurred = source is null ? null : CreateBlurredArtwork(source);
        blurredArtwork.Add(cover, blurred);
        return blurred;
    }

    private static SKImage CreateBlurredArtwork(SKImage image)
    {
        using var surface = SKSurface.Create(new SKImageInfo((int)BarGeometry.Width, (int)BarGeometry.Height));
        using var blur = SKImageFilter.CreateBlur(16, 8, SKShaderTileMode.Clamp);
        using var blurPaint = new SKPaint { ImageFilter = blur };
        var canvas = surface.Canvas;
        canvas.Clear(Background);
        canvas.DrawImage(image, CoverCrop(image, BarBounds), BarBounds, LinearSampling, blurPaint);
        canvas.DrawColor(Background.WithAlpha(201), SKBlendMode.SrcOver);
        return surface.Snapshot();
    }

    private static SKRect CoverCrop(SKImage image, SKRect destination)
    {
        float scale = Math.Max(destination.Width / image.Width, destination.Height / image.Height);
        float halfWidth = destination.Width / (2 * scale);
        float halfHeight = destination.Height / (2 * scale);
        float centerX = image.Width / 2f;
        float centerY = image.Height / 2f;
        return new(centerX - halfWidth, centerY - halfHeight, centerX + halfWidth, centerY + halfHeight);
    }

    private void DrawNowPlaying(SKCanvas canvas, SKRect bounds, NowPlayingFrame? frame)
    {
        var cover = new SKRect(bounds.Left + 2, bounds.Top + 1, bounds.Left + 26, bounds.Bottom - 1);
        if (artwork is { } image)
        {
            using var restore = new SKAutoCanvasRestore(canvas);
            using var rounded = new SKRoundRect(cover, 4, 4);
            canvas.ClipRoundRect(rounded, antialias: true);
            canvas.DrawImage(image, CoverCrop(image, cover), cover, LinearSampling);
        }
        else
        {
            Rounded(canvas, cover, 4, Button);
            Text(canvas, "♪", cover.MidX, cover.MidY, 13, Secondary);
        }

        float left = bounds.Left + NowPlayingTextOffset;
        float width = bounds.Right - left - NowPlayingTextPadding;
        if (frame is not { } track)
        {
            DrawMetadataLine(canvas, "等待播放", left, bounds.MidY, width, 12, Secondary);
            return;
        }

        bool hasArtist = !string.IsNullOrWhiteSpace(track.Artist);
        DrawMetadataLine(canvas, track.Title, left, bounds.MidY - (hasArtist ? 6.5f : 0), width,
            NowPlayingTitleSize, White);
        if (hasArtist)
            DrawMetadataLine(canvas, track.Artist, left, bounds.MidY + 7.5f, width, NowPlayingArtistSize, Secondary);
    }

    private void DrawPlaybackProgress(SKCanvas canvas, SKRect panel, SKRect reveal,
        PlaybackProgressFrame progress, ArtworkPalette? palette, float translucency)
    {
        var track = BarGeometry.PlaybackProgressTrack(panel);
        var rail = new SKRect(reveal.Left, track.Top, reveal.Right, track.Bottom);
        var railColor = InterpolateColor(ProgressRail, TranslucentButton, translucency);
        if (palette is { } colors)
            railColor = InterpolateColor(railColor, colors.Unplayed.WithAlpha(railColor.Alpha), 0.22f);

        float fraction = progress.Duration > TimeSpan.Zero
            ? (float)Math.Clamp(progress.Position / progress.Duration, 0, 1) : 0;
        float thumb = track.Left + track.Width * fraction;
        float thumbHalfWidth = 2.5f + 8.5f * progress.PressAmount;
        using (var restore = new SKAutoCanvasRestore(canvas))
        {
            using var outline = new SKRoundRect(rail, 5, 5);
            canvas.ClipRoundRect(outline, antialias: true);
            canvas.DrawColor(railColor, SKBlendMode.SrcOver);
            if (progress.Duration <= TimeSpan.Zero)
            {
                Text(canvas, "进度不可用", panel.MidX, panel.MidY, 11, White);
                return;
            }

            if (fraction > 0)
            {
                using var played = new SKAutoCanvasRestore(canvas);
                canvas.ClipRect(new(rail.Left, rail.Top, thumb, rail.Bottom));
                canvas.DrawColor(Fade(palette?.Highlight ?? Accent, 0.8f), SKBlendMode.SrcOver);
            }

            using var ticks = new SKPath();
            for (float tick = rail.Left + 6; tick < rail.Right - 5; tick += 3.5f)
            {
                ticks.MoveTo(tick, rail.Top + 4);
                ticks.LineTo(tick, rail.Bottom - 4);
            }
            Color(Background.WithAlpha(92), outline: true);
            paint.StrokeWidth = 0.85f;
            canvas.DrawPath(ticks, paint);

            Rounded(canvas, new(thumb - thumbHalfWidth, track.Top, thumb + thumbHalfWidth, track.Bottom),
                2.5f + 1.5f * progress.PressAmount, progress.CanSeek ? White : Secondary);
        }

        if (progress.PointerX is { } finger && progress.PressAmount > 0)
        {
            string minutesSeconds = progress.Position.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
            string label = progress.Position.TotalHours < 1 ? minutesSeconds
                : $"{(int)progress.Position.TotalHours}:{minutesSeconds}";
            SelectFont(label, 11);
            var labelBounds = BarGeometry.PlaybackTimeLabelBounds(panel, textFont.MeasureText(label) + 14, thumb,
                thumbHalfWidth, finger);
            float opacity = progress.PressAmount * progress.Expansion;
            Rounded(canvas, labelBounds, 5, Fade(Background.WithAlpha(230), opacity));
            Text(canvas, label, labelBounds.MidX, labelBounds.MidY, 11, Fade(White, opacity));
        }
    }

    private void DrawMetadataLine(SKCanvas canvas, string text, float x, float centerY, float width, float size,
        SKColor color)
    {
        text = FitMetadataLine(text, width, size);
        canvas.DrawText(text, x, Baseline(centerY), SKTextAlign.Left, textFont, Color(color));
    }

    private string FitMetadataLine(string text, float width, float size)
    {
        SelectFont(text, size);
        if (textFont.MeasureText(text) > width)
        {
            var letters = StringInfo.ParseCombiningCharacters(text);
            int low = 0;
            int high = letters.Length - 1;
            float budget = width - textFont.MeasureText("…");
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (textFont.MeasureText(text[..letters[middle]]) <= budget)
                    low = middle;
                else
                    high = middle - 1;
            }

            text = text[..letters[low]] + "…";
        }

        return text;
    }

    private void DrawLyrics(SKCanvas canvas, SKRect bounds, LyricFrame frame, ArtworkPalette? palette)
    {
        using var restore = new SKAutoCanvasRestore(canvas);
        canvas.ClipRect(new(bounds.Left + 6, bounds.Top, bounds.Right - 6, bounds.Bottom));

        if (frame.Current is not { } current)
        {
            Text(canvas, frame.Message ?? "♪", bounds.MidX, bounds.MidY, 12, Secondary);
            return;
        }

        float progress = frame.Transition;
        float transition = progress * progress * (3 - 2 * progress);
        var unplayed = palette?.Unplayed ?? Secondary;
        var highlight = palette?.Highlight ?? Accent;
        const float travel = 20;
        if (frame.Previous is { } previous)
            DrawSweep(canvas, bounds, previous, bounds.MidY - transition * travel, 1 - transition, unplayed, highlight);

        if (transition > 0)
            DrawSweep(canvas, bounds, current, bounds.MidY + (1 - transition) * travel, transition, unplayed, highlight);
    }

    private void DrawSweep(SKCanvas canvas, SKRect bounds, LyricSweep sweep, float centerY, float opacity,
        SKColor unplayed, SKColor highlight)
    {
        var lyric = sweep.Line.Text;
        SelectFont(lyric, 15);
        float width = textFont.MeasureText(lyric);
        float available = bounds.Width - 16;
        float overflow = Math.Max(0, width - available);
        float baseline = Baseline(centerY);
        if (sweep.HighlightWholeLine)
        {
            float lineLeft = overflow == 0 ? bounds.MidX - width / 2 : bounds.Left + 8;
            canvas.DrawText(lyric, lineLeft, baseline, SKTextAlign.Left, textFont, Color(Fade(highlight, opacity)));
            return;
        }

        float highlighted = width * sweep.Progress;
        if (sweep.Line.Words.Count > 0)
        {
            string completed = string.Concat(sweep.Line.Words.Take(sweep.CompletedWords).Select(word => word.Text));
            string active = completed + sweep.Line.Words[sweep.CompletedWords].Text;
            float start = textFont.MeasureText(completed);
            highlighted = start + (textFont.MeasureText(active) - start) * sweep.Progress;
        }

        float left = overflow == 0
            ? bounds.MidX - width / 2
            : bounds.Left + 8 - Math.Clamp(highlighted - available / 2, 0, overflow);
        canvas.DrawText(lyric, left, baseline, SKTextAlign.Left, textFont, Color(Fade(unplayed, opacity)));
        using var restore = new SKAutoCanvasRestore(canvas);
        canvas.ClipRect(new SKRect(left - 2, bounds.Top, left + highlighted, bounds.Bottom), antialias: true);
        canvas.DrawText(lyric, left, baseline, SKTextAlign.Left, textFont, Color(Fade(highlight, opacity)));
    }

    private void DrawVolumePanel(SKCanvas canvas, BarFrame frame, VolumePanel panel)
    {
        var bounds = BarGeometry.SliderBounds(frame.Layout, panel.Slot);
        using var restore = new SKAutoCanvasRestore(canvas);
        if (panel.Progress < 1)
        {
            var anchor = BarGeometry.Bounds(frame.Layout, panel.Slot);
            float hiddenWidth = bounds.Width * (1 - panel.Progress);
            var reveal = bounds;
            if (bounds.Right < anchor.Left)
                reveal.Left += hiddenWidth;
            else
                reveal.Right -= hiddenWidth;

            canvas.SaveLayer(bounds, Color(Fade(SKColors.White, panel.Progress)));
            canvas.ClipRect(reveal, antialias: true);
        }

        DrawSlider(canvas, bounds, frame.Volume, frame.Muted, panel.Dragging);
    }

    private void DrawSlider(SKCanvas canvas, SKRect panel, float volume, bool muted, bool dragging)
    {
        var track = BarGeometry.SliderTrack(panel);
        var level = Math.Clamp(volume, 0, 1);
        var thumb = track.Left + track.Width * level;
        Rounded(canvas, panel, 6, new SKColor(0xff30333a));
        Speaker(canvas, panel.Left + 16, panel.MidY, muted || level == 0);
        Rounded(canvas, track, 2, new SKColor(0xff666c77));
        if (level > 0)
            Rounded(canvas, new(track.Left, track.Top, thumb, track.Bottom), 2, muted ? Secondary : Accent);
        canvas.DrawCircle(thumb, track.MidY, dragging ? 5 : 4, Color(dragging ? Accent : White));
        Text(canvas, $"{MathF.Round(level * 100):0}%", panel.Right - 19, panel.MidY, 10, White);
    }

    private void Speaker(SKCanvas canvas, float centerX, float centerY, bool muted)
    {
        using var restore = new SKAutoCanvasRestore(canvas);
        canvas.Translate(centerX - 1, centerY);
        using var cone = new SKPath();
        cone.MoveTo(-7, -2.5f);
        cone.LineTo(-4, -2.5f);
        cone.LineTo(0, -6);
        cone.LineTo(0, 6);
        cone.LineTo(-4, 2.5f);
        cone.LineTo(-7, 2.5f);
        cone.Close();
        canvas.DrawPath(cone, Color(White));
        Color(White, true);
        paint.StrokeCap = SKStrokeCap.Round;
        paint.StrokeWidth = 1.15f;
        if (muted)
        {
            canvas.DrawLine(3, -2, 7, 2, paint);
            canvas.DrawLine(3, 2, 7, -2, paint);
        }
        else
        {
            canvas.DrawArc(new(-3, -4, 6, 4), -49, 98, false, paint);
            canvas.DrawArc(new(-5, -7, 10, 7), -46, 92, false, paint);
        }
    }

    private void Text(SKCanvas canvas, string text, float x, float centerY, float size, SKColor color)
    {
        SelectFont(text, size);
        canvas.DrawText(text, x, Baseline(centerY), SKTextAlign.Center, textFont, Color(color));
    }

    private void SelectFont(string text, float size)
    {
        textFont.Size = size;
        textFont.Typeface = uiTypeface;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value < 128 || uiTypeface.ContainsGlyph(rune.Value))
                continue;

            if (!fallbackFonts.TryGetValue(rune.Value, out var font))
            {
                font = SKFontManager.Default.MatchCharacter(rune.Value) ?? uiTypeface;
                fallbackFonts.Add(rune.Value, font);
            }

            textFont.Typeface = font;
            break;
        }
    }

    private float Baseline(float centerY) => centerY - (textFont.Metrics.Ascent + textFont.Metrics.Descent) / 2;

    private void Rounded(SKCanvas canvas, SKRect rect, float radius, SKColor color, bool outline = false)
    {
        Color(color, outline);
        paint.StrokeWidth = 0.75f;
        canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    private SKPaint Color(SKColor color, bool outline = false)
    {
        paint.Color = color;
        paint.Style = outline ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
        return paint;
    }

    private static SKColor Fade(SKColor color, float opacity) => color.WithAlpha((byte)(opacity * color.Alpha));

    private static SKColor InterpolateColor(SKColor from, SKColor to, float progress)
    {
        if (progress <= 0)
            return from;
        if (progress >= 1)
            return to;

        return new(Channel(from.Red, to.Red), Channel(from.Green, to.Green), Channel(from.Blue, to.Blue),
            Channel(from.Alpha, to.Alpha));

        byte Channel(byte start, byte end) => (byte)MathF.Round(start + (end - start) * progress);
    }

    public void Dispose()
    {
        foreach (var image in blurredArtwork.Values)
            image?.Dispose();
        artwork?.Dispose();
        textFont.Dispose();
        foreach (var font in fallbackFonts.Values.Distinct())
        {
            if (!ReferenceEquals(font, uiTypeface))
                font.Dispose();
        }

        uiTypeface.Dispose();
        paint.Dispose();
    }
}
