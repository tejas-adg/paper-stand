using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace FileShelf;

internal sealed partial class MediaPlayback
{
    private static SolidColorBrush VideoBrush(uint argb) => new(Windows.UI.Color.FromArgb(
        (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));

    private void UpdateClock(long elapsed, long total)
    {
        var end = total > 0 ? FormatTime(total) : "\u2014";
        var left = _video ? FormatTime(elapsed) : $"{FormatTime(elapsed)} / {end}";
        if (_clock.Text != left) _clock.Text = left;
        if (_endClock != null && _endClock.Text != end) _endClock.Text = end;
    }

    internal Task QueueVideoPreviewAsync(StorageFile file, CancellationToken token) =>
        _posterPreparation = PrepareVideoPreviewAsync(file, token);

    private async Task PrepareVideoPreviewAsync(StorageFile file, CancellationToken token)
    {
        if (!_video || _poster is null) return;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var limit = deadline.Token;
        try
        {
            ValidatePath(_path);
            var posterTask = RenderPosterAsync(_path, limit);
            var duration = await ReadVideoDurationAsync(file, limit);
            if (_disposed || token.IsCancellationRequested) return;
            if (duration > 0)
            {
                _durationMetadata = duration;
                if (_player is null) UpdateClock(0, duration);
            }
            var result = await posterTask;
            if (_disposed || token.IsCancellationRequested) return;
            if (_durationMetadata == 0 && result.Duration > 0)
            {
                _durationMetadata = result.Duration;
                if (_player is null) UpdateClock(0, result.Duration);
            }
            if (result.Png is { Length: > 0 } bytes)
            {
                await LoadPosterFramesAsync(bytes, limit);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Debug.WriteLine($"Video preview unavailable: {ex.Message}"); }
    }

    private static async Task<long> ReadVideoDurationAsync(StorageFile file, CancellationToken token)
    {
        try
        {
            var info = await file.Properties.GetVideoPropertiesAsync().AsTask(token);
            return (long)info.Duration.TotalMilliseconds;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Windows video metadata unavailable: {ex.Message}");
            return 0;
        }
    }

    private static async Task<(byte[]? Png, long Duration)> RenderPosterAsync(string path, CancellationToken token, long atMs = 0)
    {
        try
        {
            var ffmpeg = DocumentViews.FindFfmpeg();
            if (ffmpeg is null) return default;
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            RejectPlaylistContent(file);
            var start = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            // Restrict the local poster decoder to single-file video containers. MOV drefs default off.
            foreach (var arg in new[]
            {
                "-hide_banner", "-nostdin", "-nostats", "-loglevel", "info",
                "-protocol_whitelist", "file,pipe", "-format_whitelist",
                "mov,matroska,avi,mpegts,mpeg,flv,asf,ogg,rm,ivf,mxf",
                "-max_alloc", "268435456", "-max_pixels", "67108864",
                "-threads", "2", "-filter_threads", "1"
            }) start.ArgumentList.Add(arg);
            if (atMs > 0)
            {
                start.ArgumentList.Add("-ss");
                start.ArgumentList.Add((atMs / 1000.0).ToString("0.000", CultureInfo.InvariantCulture));
            }
            var scale = atMs == 0 ? "min(1,min(1280/iw,720/ih))" : "min(1,min(640/iw,360/ih))";
            foreach (var arg in new[]
            {
                "-i", path, "-map", "0:V:0", "-frames:v", "1",
                "-vf", $"scale=w='max(1,trunc(iw*{scale}))':h='max(1,trunc(ih*{scale}))',setsar=1",
                "-c:v", "png", "-f", "image2pipe", "pipe:1"
            }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            if (process is null) return default;
            using var registration = token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            });
            var diagnostics = ReadPrefixAsync(process.StandardError.BaseStream, 16 * 1024, token);
            var png = ReadPrefixAsync(process.StandardOutput.BaseStream, 4 * 1024 * 1024, token);
            await Task.WhenAll(diagnostics, png, process.WaitForExitAsync(token)).ConfigureAwait(false);
            var report = Encoding.UTF8.GetString(await diagnostics.ConfigureAwait(false));
            var match = Regex.Match(report, @"(?m)^\s*Duration: (\d+:\d{2}:\d{2}(?:\.\d+)?),");
            // Split hours separately: TimeSpan's hour field is restricted to 0-23.
            var units = match.Success ? match.Groups[1].Value.Split(':') : [];
            var ms = units.Length == 3 && TimeSpan.TryParse("00:" + units[1] + ":" + units[2],
                CultureInfo.InvariantCulture, out var remainder) &&
                int.TryParse(units[0], CultureInfo.InvariantCulture, out var hours)
                ? (long)(remainder.TotalMilliseconds + hours * 3600000.0) : 0;
            return (process.ExitCode == 0 ? await png.ConfigureAwait(false) : null, ms);
        }
        catch (OperationCanceledException) { return default; }
        catch (Exception ex)
        {
            Debug.WriteLine($"First video frame unavailable: {ex.Message}");
            return default;
        }
    }

    private static async Task<byte[]> ReadPrefixAsync(Stream stream, int limit, CancellationToken token)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            var remaining = limit - (int)memory.Length;
            if (remaining > 0) memory.Write(buffer, 0, Math.Min(count, remaining));
        }
        return memory.ToArray();
    }
}
