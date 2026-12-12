using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace FileShelf;

internal sealed partial class MediaPlayback
{
    private bool _manualVideoPaused;
    private bool _pauseHasSeek;
    private long _pauseTargetMs;
    private long _scrubVersion;
    private const double ManualPauseMilliseconds = 500;
    private static readonly int[] ManualBlurRadii = [15, 10, 6, 3, 1];
    private CancellationTokenSource? _manualPauseCancellation;
    private CancellationTokenSource? _manualResumeCancellation;
    private WriteableBitmap[]? _manualPauseLevels;
    private long _loadedScrubVersion;
    private double _manualBlur;
    private CancellationTokenSource? _scrubCancellation;

    private async Task PauseVideoAsync()
    {
        var player = _player!;
        _manualVideoPaused = true;
        _pauseHasSeek = false;
        _manualPauseLevels = null;
        _manualBlur = 0;
        _pauseTargetMs = Math.Max(0, player.Time);
        player.SetPause(true);
        _play.Content = "Play";
        UpdateClock(_pauseTargetMs, _durationMetadata);

        if (_packed is not { } packed || _bitmap is not { } sharp ||
            _poster is null || _posterNext is null || _posterScrim is null || _posterCaption is null) return;
        using var animation = new CancellationTokenSource();
        _manualPauseCancellation = animation;
        var token = animation.Token;
        var width = sharp.PixelWidth;
        var height = sharp.PixelHeight;
        var source = (byte[])packed.Clone();
        try
        {
            var still = await Task.Run(() => Downsample(source, width, height, token), token);
            var blur = await Task.Run(() => MakeBlurLevels(still.Bytes, still.Width, still.Height,
                token, ManualBlurRadii), token);
            token.ThrowIfCancellationRequested();
            var levels = blur.Take(blur.Length - 1)
                .Select(frame => MakePosterBitmap(frame, still.Width, still.Height)).Append(sharp).ToArray();
            _manualPauseLevels = levels;
            if (_playAgain is not null) _playAgain.Visibility = Visibility.Collapsed;
            await AnimatePosterAsync(eased => RenderManualBlur(levels, eased), token, ManualPauseMilliseconds);
            ShowPausedStill(levels[0]);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Debug.WriteLine($"Video pause effect unavailable: {ex.Message}"); }
        finally { if (ReferenceEquals(_manualPauseCancellation, animation)) _manualPauseCancellation = null; }
    }

    private static (byte[] Bytes, int Width, int Height) Downsample(byte[] packed, int width, int height, CancellationToken token)
    {
        var scale = Math.Min(1.0, Math.Min(640.0 / width, 360.0 / height));
        if (scale >= 1) return (packed, width, height);
        var w = Math.Max(1, (int)(width * scale));
        var h = Math.Max(1, (int)(height * scale));
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < w; x++)
            {
                var from = (y * height / h * width + x * width / w) * 4;
                var to = (y * w + x) * 4;
                (pixels[to], pixels[to + 1], pixels[to + 2], pixels[to + 3]) =
                    (packed[from], packed[from + 1], packed[from + 2], packed[from + 3]);
            }
        }
        return (pixels, w, h);
    }

    private void RenderManualBlur(WriteableBitmap[] levels, double amount)
    {
        if (_poster is null || _posterNext is null || _posterScrim is null || _posterCaption is null) return;
        _manualBlur = amount;
        _image.Source = null;
        _poster.Visibility = Visibility.Visible;
        _posterNext.Visibility = Visibility.Visible;
        _posterScrim.Visibility = Visibility.Visible;
        _posterCaption.Visibility = Visibility.Visible;
        _placeholder.Visibility = Visibility.Visible;
        _placeholder.Text = "Video Paused";
        MixBlurLevels(levels, 1 - amount);
        _posterScrim.Opacity = amount;
        _posterCaption.Opacity = amount * amount;
    }

    private async Task ResumeVideoAsync()
    {
        if (_player is not { } player) return;
        using var animation = new CancellationTokenSource();
        _manualResumeCancellation = animation;
        _manualPauseCancellation?.Cancel();
        CancelScrub();
        _seek.IsEnabled = false;
        _play.Content = "Pause";
        var token = animation.Token;
        try
        {
            if (_pauseHasSeek && _loadedScrubVersion != _scrubVersion)
            {
                // A quick Play after a drag may beat the preview decoder. Give the
                // final position a bounded chance to supply the matching still.
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromMilliseconds(500));
                try
                {
                    var result = await RenderPosterAsync(_path, deadline.Token, PreviewTimestamp(_pauseTargetMs));
                    var levels = result.Png is { Length: > 0 } png
                        ? await DecodeScrubLevelsAsync(png, true, deadline.Token) : null;
                    if (levels is not null)
                    {
                        _manualPauseLevels = levels;
                        _manualBlur = 1;
                        _loadedScrubVersion = _scrubVersion;
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            }
            token.ThrowIfCancellationRequested();
            if (_manualPauseLevels is { Length: > 1 } frames && _manualBlur > 0)
            {
                var from = _manualBlur;
                await AnimatePosterAsync(eased => RenderManualBlur(frames, from * (1 - eased)),
                    token, ManualPauseMilliseconds * from);
                // Hold the sharp still until VLC delivers the first resumed frame.
                MixPoster(frames[^1], null, 0);
                if (_posterNext is not null) _posterNext.Visibility = Visibility.Collapsed;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Debug.WriteLine($"Video resume effect unavailable: {ex.Message}"); }
        finally { if (ReferenceEquals(_manualResumeCancellation, animation)) _manualResumeCancellation = null; }

        if (_disposed || token.IsCancellationRequested || !ReferenceEquals(_player, player)) return;
        if (_pauseHasSeek && player.IsSeekable)
        {
            lock (_frameGate) _latestFrame = null;
            player.Time = PreviewTimestamp(_pauseTargetMs);
        }
        if (_posterScrim is not null) _posterScrim.Visibility = Visibility.Collapsed;
        if (_posterCaption is not null) _posterCaption.Visibility = Visibility.Collapsed;
        _manualPauseLevels = null;
        _manualVideoPaused = false;
        player.SetPause(false);
    }

    private long PreviewTimestamp(long target) =>
        Math.Clamp(target, 0, Math.Max(0, _durationMetadata - 100));

    private void QueuePausedScrub(long time)
    {
        _pauseHasSeek = true;
        _pauseTargetMs = time;
        UpdateClock(time, _durationMetadata);
        ++_scrubVersion;
        if (_scrubCancellation is not null) return;
        _scrubCancellation = new CancellationTokenSource();
        _ = ProcessPausedScrubAsync(_scrubCancellation);
    }

    private void CancelScrub()
    {
        _scrubCancellation?.Cancel();
        _scrubCancellation = null;
    }

    private async Task ProcessPausedScrubAsync(CancellationTokenSource session)
    {
        using (session)
        {
            var token = session.Token;
            try
            {
                // At most one decoder job at a time; pick up the newest slider target on each pass.
                do
                {
                    await Task.Delay(40, token);
                    while (_manualPauseCancellation is not null) await Task.Delay(20, token);
                    var version = _scrubVersion;
                    var target = PreviewTimestamp(_pauseTargetMs);
                    WriteableBitmap[]? levels;
                    var manual = _manualVideoPaused;
                    if (!manual && target == 0 && _posterFrames is { Length: > 0 } openings) levels = [openings[0]];
                    else
                    {
                        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                        deadline.CancelAfter(TimeSpan.FromSeconds(2));
                        var result = await RenderPosterAsync(_path, deadline.Token, target);
                        levels = result.Png is { Length: > 0 } png
                            ? await DecodeScrubLevelsAsync(png, manual, token) : null;
                    }
                    token.ThrowIfCancellationRequested();
                    // Intermediate completed frames show motion during a continuous drag; always
                    // converge to the latest point once the pointer settles.
                    if (levels is { Length: > 0 })
                    {
                        ShowPausedStill(levels[0]);
                        if (manual)
                        {
                            _manualPauseLevels = levels;
                            _manualBlur = 1;
                            _loadedScrubVersion = version;
                        }
                    }
                    if (version == _scrubVersion) break;
                }
                while (true);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Debug.WriteLine($"Video scrubbing preview unavailable: {ex.Message}"); }
            finally { if (ReferenceEquals(_scrubCancellation, session)) _scrubCancellation = null; }
        }
    }

    private static async Task<WriteableBitmap[]?> DecodeScrubLevelsAsync(byte[] png, bool manual, CancellationToken token)
    {
        using var data = new MemoryStream(png, writable: false);
        using var stream = data.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
        var width = checked((int)decoder.PixelWidth);
        var height = checked((int)decoder.PixelHeight);
        if (width is < 1 or > MaxWidth || height is < 1 or > MaxHeight) return null;
        var pixels = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)
            .AsTask(token)).DetachPixelData();
        var still = await Task.Run(() => Downsample(pixels, width, height, token), token);
        var radii = manual ? ManualBlurRadii : [Math.Max(1, (int)Math.Round(25 * still.Height / 720.0))];
        var blur = await Task.Run(() => MakeBlurLevels(still.Bytes, still.Width, still.Height, token, radii), token);
        token.ThrowIfCancellationRequested();
        return (manual ? blur : blur.Take(1)).Select(frame => MakePosterBitmap(frame, still.Width, still.Height)).ToArray();
    }

    private void ShowPausedStill(WriteableBitmap frame)
    {
        if (_poster is null || _posterNext is null || _posterScrim is null || _posterCaption is null) return;
        _image.Source = null;
        MixPoster(frame, null, 0);
        _poster.Visibility = Visibility.Visible;
        _posterNext.Visibility = Visibility.Collapsed;
        _posterScrim.Opacity = 1;
        _posterScrim.Visibility = Visibility.Visible;
        _placeholder.Text = "Video Paused";
        _placeholder.Visibility = Visibility.Visible;
        _posterCaption.Opacity = 1;
        _posterCaption.Visibility = Visibility.Visible;
    }
}
