using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.UI.ViewManagement;

namespace FileShelf;

internal sealed partial class MediaPlayback
{
    private Image? _posterNext;
    private WriteableBitmap[]? _posterFrames;
    private Task? _posterPreparation;
    private CancellationTokenSource? _revealCancellation;
    private CancellationTokenSource? _outroCancellation;
    private bool _showingReplay;

    private async Task LoadPosterFramesAsync(byte[] png, CancellationToken token)
    {
        using var buffer = new MemoryStream(png, writable: false);
        using var stream = buffer.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
        var width = checked((int)decoder.PixelWidth);
        var height = checked((int)decoder.PixelHeight);
        if (width is < 1 or > MaxWidth || height is < 1 or > MaxHeight) return;
        var pixels = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask(token)).DetachPixelData();
        var frames = await Task.Run(() => MakeBlurLevels(pixels, width, height, token), token);
        if (_disposed || token.IsCancellationRequested || _poster is null) return;
        _posterFrames = frames.Select(bytes => MakePosterBitmap(bytes, width, height)).ToArray();
        if (_player is null) ResetPosterReveal();
    }

    private static byte[][] MakeBlurLevels(byte[] source, int width, int height, CancellationToken token, int[]? chosenRadii = null)
    {
        // Every level comes from the same decoded frame, at playback's dimensions.
        // Separable running averages keep the work bounded independently of radius.
        int[] radii = chosenRadii ?? [25, 18, 12, 8, 4, 2, 1];
        var frames = new byte[radii.Length + 1][];
        var scratch = new byte[source.Length];
        foreach (var (radius, index) in radii.Select((value, at) => (value, at)))
        {
            var frame = new byte[source.Length];
            BlurPass(source, scratch, width, height, radius, true, token);
            BlurPass(scratch, frame, width, height, radius, false, token);
            BlurPass(frame, scratch, width, height, radius, true, token);
            BlurPass(scratch, frame, width, height, radius, false, token);
            frames[index] = frame;
        }
        frames[^1] = source;
        return frames;
    }

    private static void BlurPass(byte[] source, byte[] destination, int width, int height,
        int radius, bool horizontal, CancellationToken token)
    {
        var lineCount = horizontal ? height : width;
        var lineLength = horizontal ? width : height;
        var step = horizontal ? 4 : width * 4;
        var pitch = horizontal ? width * 4 : 4;
        var size = radius * 2 + 1;
        for (int line = 0; line < lineCount; line++)
        {
            if ((line & 31) == 0) token.ThrowIfCancellationRequested();
            var start = line * pitch;
            int b = 0, g = 0, r = 0;
            for (int n = -radius; n <= radius; n++)
            {
                var at = start + Math.Clamp(n, 0, lineLength - 1) * step;
                b += source[at]; g += source[at + 1]; r += source[at + 2];
            }
            for (int n = 0; n < lineLength; n++)
            {
                var at = start + n * step;
                destination[at] = (byte)(b / size);
                destination[at + 1] = (byte)(g / size);
                destination[at + 2] = (byte)(r / size);
                destination[at + 3] = 255;
                var head = start + Math.Min(n + radius + 1, lineLength - 1) * step;
                var tail = start + Math.Max(n - radius, 0) * step;
                b += source[head] - source[tail];
                g += source[head + 1] - source[tail + 1];
                r += source[head + 2] - source[tail + 2];
            }
        }
    }

    private void ResetPosterReveal()
    {
        if (_poster is null || _posterNext is null || _posterScrim is null) return;
        _poster.Source = _posterFrames?[0];
        _poster.Opacity = 1;
        _poster.Visibility = Visibility.Visible;
        _posterNext.Source = null;
        _posterNext.Opacity = 0;
        _posterNext.Visibility = Visibility.Collapsed;
        _posterScrim.Opacity = 1;
        _posterScrim.Visibility = Visibility.Visible;
        if (_posterCaption is not null)
        {
            _posterCaption.Opacity = 1;
            _posterCaption.Visibility = Visibility.Visible;
        }
        if (_playAgain is not null)
        {
            _playAgain.Visibility = _showingReplay ? Visibility.Visible : Visibility.Collapsed;
            _playAgain.IsHitTestVisible = _showingReplay;
            _playAgain.IsTabStop = _showingReplay;
        }
        _placeholder.Text = _showingReplay ? "Video Paused" : "Video Preview";
        _placeholder.Opacity = .9;
        _placeholder.Visibility = Visibility.Visible;
    }

    private void SetReplaySeekPosition(double percent)
    {
        _updatingSeek = true;
        try { _seek.Value = percent; }
        finally { _updatingSeek = false; }
        UpdateClock((long)Math.Round(_durationMetadata * percent / 100), _durationMetadata);
    }

    private async Task RevealFirstFrameAsync(CancellationToken token, double rewindFrom = 0)
    {
        void Rewind(double eased)
        {
            if (rewindFrom > 0) SetReplaySeekPosition(rewindFrom * (1 - eased));
        }

        if (_posterPreparation is { } preparation)
        {
            try { await preparation.WaitAsync(TimeSpan.FromSeconds(2), token); }
            catch (TimeoutException) { /* A slow poster must not block playback. */ }
        }
        if (_posterFrames is not { Length: > 1 } frames ||
            _poster is null || _posterNext is null || _posterScrim is null)
        {
            if (rewindFrom > 0) await AnimatePosterAsync(Rewind, token);
            return;
        }
        _poster.Visibility = Visibility.Visible;
        _posterNext.Visibility = Visibility.Visible;
        await AnimatePosterAsync(eased =>
        {
            Rewind(eased);
            MixBlurLevels(frames, eased);
            _posterScrim.Opacity = 1 - eased;
            if (_posterCaption is not null) _posterCaption.Opacity = Math.Pow(1 - eased, 2);
        }, token);
        // Keep the sharp still visible until the playback decoder delivers its first frame.
        _poster.Source = frames[^1];
        _posterNext.Opacity = 0;
        _posterNext.Visibility = Visibility.Collapsed;
        _posterScrim.Visibility = Visibility.Collapsed;
        if (_posterCaption is not null) _posterCaption.Visibility = Visibility.Collapsed;
        _placeholder.Visibility = Visibility.Collapsed;
    }

    private static async Task AnimatePosterAsync(Action<double> render, CancellationToken token, double milliseconds = 1500)
    {
        var clock = Stopwatch.StartNew();
        var duration = new UISettings().AnimationsEnabled ? milliseconds : 0;
        for (;;)
        {
            token.ThrowIfCancellationRequested();
            var t = duration == 0 ? 1 : Math.Clamp(clock.Elapsed.TotalMilliseconds / duration, 0, 1);
            render(t * t * (3 - 2 * t));
            if (t >= 1) break;
            await Task.Delay(16, token);
        }
    }

    private static WriteableBitmap MakePosterBitmap(byte[] bytes, int width, int height)
    {
        var bitmap = new WriteableBitmap(width, height);
        using (var target = bitmap.PixelBuffer.AsStream()) target.Write(bytes);
        bitmap.Invalidate();
        return bitmap;
    }

    private void MixBlurLevels(WriteableBitmap[] frames, double progress)
    {
        var position = Math.Clamp(progress, 0, 1) * (frames.Length - 1);
        var index = Math.Min((int)position, frames.Length - 2);
        MixPoster(frames[index], frames[index + 1], position - index);
    }

    private void MixPoster(WriteableBitmap back, WriteableBitmap? front, double blend)
    {
        if (_poster is null || _posterNext is null) return;
        if (!ReferenceEquals(_poster.Source, back)) _poster.Source = back;
        if (!ReferenceEquals(_posterNext.Source, front)) _posterNext.Source = front;
        _poster.Opacity = front is null ? 1 - blend : 1;
        _posterNext.Opacity = front is null ? 0 : blend;
    }

    private void SetTransportAvailable(bool available)
    {
        _play.IsEnabled = available;
        _play.IsTabStop = available;
        _play.IsHitTestVisible = available;
    }

    private async Task ReturnToPosterAsync()
    {
        if (_outroCancellation is not null || _disposed) return;
        _timer.Stop();
        _seek.IsEnabled = false;
        _updatingSeek = true;
        _seek.Value = 100;
        _updatingSeek = false;
        UpdateClock(_durationMetadata, _durationMetadata);
        SetTransportAvailable(false);

        using var outro = new CancellationTokenSource();
        _outroCancellation = outro;
        try
        {
            if (_packed is { } last && _bitmap is { } sharp &&
                _poster is not null && _posterNext is not null && _posterScrim is not null &&
                _posterCaption is not null && _playAgain is not null)
            {
                var width = sharp.PixelWidth;
                var height = sharp.PixelHeight;
                var pixels = (byte[])last.Clone();
                var levels = await Task.Run(() => MakeBlurLevels(pixels, width, height, outro.Token), outro.Token);
                outro.Token.ThrowIfCancellationRequested();
                var finalFrames = levels.Take(levels.Length - 1)
                    .Select(bytes => MakePosterBitmap(bytes, width, height)).Append(sharp).ToArray();

                _image.Source = null;
                _poster.Visibility = Visibility.Visible;
                _posterNext.Visibility = Visibility.Visible;
                _posterScrim.Visibility = Visibility.Visible;
                _posterScrim.Opacity = 0;
                _placeholder.Text = "Video Paused";
                _placeholder.Visibility = Visibility.Visible;
                _posterCaption.Opacity = 0;
                _posterCaption.Visibility = Visibility.Visible;
                _playAgain.Visibility = Visibility.Visible;
                _playAgain.IsHitTestVisible = false;
                _playAgain.IsTabStop = false;
                await AnimatePosterAsync(eased =>
                {
                    // Blur the last frame first, then dissolve to the already blurred opening frame.
                    const double dissolveAt = .64;
                    if (eased < dissolveAt) MixBlurLevels(finalFrames, 1 - eased / dissolveAt);
                    else MixPoster(finalFrames[0], _posterFrames?[0], (eased - dissolveAt) / (1 - dissolveAt));
                    _posterScrim.Opacity = eased;
                    _posterCaption.Opacity = Math.Pow(eased, 2);
                    _updatingSeek = true;
                    _seek.Value = 100 * (1 - eased);
                    _updatingSeek = false;
                    UpdateClock((long)(_durationMetadata * (1 - eased)), _durationMetadata);
                }, outro.Token);
            }
        }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception ex) { Debug.WriteLine($"Video outro unavailable: {ex.Message}"); }
        finally
        {
            _outroCancellation = null;
            if (!_disposed)
            {
                _showingReplay = true;
                ReleasePlayer();
                if (_poster is not null) _poster.Opacity = 1;
                _updatingSeek = true;
                _seek.Value = 0;
                _updatingSeek = false;
                _seekBlockedUntil = 0;
                _pauseTargetMs = 0;
                _seek.IsEnabled = _durationMetadata > 0;
                _play.Content = "Play";
                SetTransportAvailable(true);
                if (_playAgain is not null)
                {
                    _playAgain.IsTabStop = true;
                    _playAgain.Focus(FocusState.Programmatic);
                }
            }
        }
    }
}
