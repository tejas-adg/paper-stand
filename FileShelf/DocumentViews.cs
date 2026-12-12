using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace FileShelf;

internal sealed class DocumentViews
{
    private const uint PdfLimit = 2048;
    private const uint ImageLimit = 2560;
    private readonly CancellationToken _token;
    private readonly Action<string>? _onStatus;
    private readonly Grid _root = new();
    private readonly ScrollViewer _viewport = new();
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _counter = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _previous;
    private readonly Button _next;
    private PdfDocument? _document;
    private uint _page;
    private bool _busy;
    private int _width;
    private int _height;

    private DocumentViews(CancellationToken token, Action<string>? onStatus, bool isPdf)
    {
        _token = token;
        _onStatus = onStatus;
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 6)
        };
        var title = isPdf ? "PDF preview" : "Image preview";
        AutomationProperties.SetName(_viewport, title);
        AutomationProperties.SetName(_image, isPdf ? "Rendered PDF page" : "Selected image");

        _previous = MakeButton("‹", "Previous page", async () => { if (_page > 0) await NavigateAsync(_page - 1); });
        _next = MakeButton("›", "Next page", async () =>
        {
            if (_document is not null && _page + 1 < _document.PageCount) await NavigateAsync(_page + 1);
        });
        if (isPdf)
        {
            toolbar.Children.Add(_previous);
            toolbar.Children.Add(_counter);
            toolbar.Children.Add(_next);
        }
        toolbar.Children.Add(MakeButton("Fit", "Fit to preview", () => Fit()));
        toolbar.Children.Add(MakeButton("−", "Zoom out", () => ZoomBy(1f / 1.25f)));
        toolbar.Children.Add(MakeButton("+", "Zoom in", () => ZoomBy(1.25f)));

        _viewport.ZoomMode = ZoomMode.Enabled;
        _viewport.MinZoomFactor = 1;
        _viewport.MaxZoomFactor = 4;
        _viewport.HorizontalScrollMode = ScrollMode.Enabled;
        _viewport.VerticalScrollMode = ScrollMode.Enabled;
        _viewport.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        _viewport.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _viewport.HorizontalContentAlignment = HorizontalAlignment.Center;
        _viewport.VerticalContentAlignment = VerticalAlignment.Center;
        _viewport.Content = _image;
        _viewport.SizeChanged += (_, _) => ResizeImage();
        var body = new Grid();
        body.Children.Add(_viewport);
        _message.Margin = new Thickness(12);
        _message.HorizontalAlignment = HorizontalAlignment.Center;
        _message.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        body.Children.Add(_message);
        _root.Children.Add(toolbar);
        Grid.SetRow(body, 1);
        _root.Children.Add(body);
        _root.Loaded += (_, _) => ResizeImage();
        _root.Unloaded += (_, _) => { _document = null; _image.Source = null; };
    }

    public static async Task<FrameworkElement> CreateAsync(StorageFile file, CancellationToken token, Action<string>? onStatus = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        token.ThrowIfCancellationRequested();
        bool isPdf = string.Equals(file.FileType, ".pdf", StringComparison.OrdinalIgnoreCase);
        var view = new DocumentViews(token, onStatus, isPdf);
        if (isPdf)
        {
            view._document = await PdfDocument.LoadFromFileAsync(file).AsTask(token);
            if (view._document.PageCount == 0) throw new InvalidOperationException("This PDF has no pages to preview.");
            await view.RenderPageAsync(0);
        }
        else await view.LoadImageAsync(file);
        token.ThrowIfCancellationRequested();
        return view._root;
    }

    private async Task RenderPageAsync(uint index)
    {
        _token.ThrowIfCancellationRequested();
        var document = _document ?? throw new InvalidOperationException("The PDF is no longer open.");
        using var page = document.GetPage(index);
        using var stream = new InMemoryRandomAccessStream();
        var size = page.Size;
        double max = Math.Max(size.Width, size.Height);
        if (!double.IsFinite(max) || max <= 0) throw new InvalidOperationException("This PDF page has an invalid size.");
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Clamp(Math.Round(size.Width * (PdfLimit / max)), 1, PdfLimit),
            DestinationHeight = (uint)Math.Clamp(Math.Round(size.Height * (PdfLimit / max)), 1, PdfLimit),
            BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255)
        };
        await page.RenderToStreamAsync(stream, options).AsTask(_token);
        stream.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream).AsTask(_token);
        _token.ThrowIfCancellationRequested();
        ShowBitmap(bitmap);
        _page = index;
        string label = $"Page {index + 1:N0} of {document.PageCount:N0}";
        _counter.Text = label;
        Report(label);
        UpdateNavigation();
    }

    private async Task NavigateAsync(uint index)
    {
        if (_busy || _token.IsCancellationRequested || _document is null) return;
        _busy = true;
        _message.Visibility = Visibility.Collapsed;
        UpdateNavigation();
        try { await RenderPageAsync(index); }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!_token.IsCancellationRequested)
            {
                _message.Text = $"Could not preview page {index + 1:N0}.";
                _message.Visibility = Visibility.Visible;
                Report(_message.Text);
            }
        }
        finally
        {
            _busy = false;
            if (!_token.IsCancellationRequested) UpdateNavigation();
        }
    }

    private void UpdateNavigation()
    {
        _previous.IsEnabled = !_busy && _page > 0;
        _next.IsEnabled = !_busy && _document is not null && _page + 1 < _document.PageCount;
    }

    private void ShowBitmap(BitmapImage bitmap)
    {
        ShowSource(bitmap, bitmap.PixelWidth, bitmap.PixelHeight);
    }

    private void ShowSource(ImageSource source, int width, int height)
    {
        _width = width;
        _height = height;
        _image.Source = source;
        ResizeImage();
        Fit();
    }

    private void ResizeImage()
    {
        if (_width <= 0 || _height <= 0 || _viewport.ActualWidth < 1 || _viewport.ActualHeight < 1) return;
        double scale = Math.Min(_viewport.ActualWidth / _width, _viewport.ActualHeight / _height);
        _image.Width = Math.Max(1, Math.Floor(_width * scale));
        _image.Height = Math.Max(1, Math.Floor(_height * scale));
    }

    private void Fit() => _viewport.ChangeView(0, 0, 1, true);

    private void ZoomBy(float amount)
    {
        float destination = Math.Clamp(_viewport.ZoomFactor * amount, 1, 4);
        _viewport.ChangeView(null, null, destination);
    }

    private void Report(string status)
    {
        if (!_token.IsCancellationRequested) _onStatus?.Invoke(status);
    }

    private static Button MakeButton(string label, string name, Action action)
    {
        var button = new Button { Content = label };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private const long MaxImageInput = 128L * 1024 * 1024;
    private const int MaxImagePixels = 100_000_000;
    private const int MaxPreviewBytes = 32 * 1024 * 1024;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".jfi", ".jif", ".png", ".apng", ".gif", ".bmp", ".dib", ".rle",
        ".tif", ".tiff", ".webp", ".heic", ".heif", ".heics", ".heifs", ".hif", ".avif", ".avifs",
        ".ico", ".cur", ".ani", ".wdp", ".hdp", ".jxr", ".jxl", ".jp2", ".j2k", ".j2c", ".jpc", ".jpf", ".jpx", ".jpm",
        ".svg", ".svgz", ".tga", ".targa", ".qoi", ".pcx", ".dcx", ".psd", ".psb", ".dds", ".exr", ".hdr", ".pic",
        ".pbm", ".pgm", ".ppm", ".pnm", ".pam", ".pfm", ".pict", ".pct", ".sgi", ".rgb", ".rgba", ".bw",
        ".xbm", ".xpm", ".sun", ".ras", ".dpx", ".cin", ".fits", ".fit", ".fts", ".ktx", ".ktx2", ".pvr",
        ".dng", ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".srf", ".sr2", ".raf", ".orf", ".rw2",
        ".pef", ".rwl", ".raw", ".mrw", ".3fr", ".iiq", ".mos", ".erf", ".kdc", ".dcr", ".srw", ".x3f"
    };

    public static bool IsImageExtension(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension)) return false;
        string normalized = extension[0] == '.' ? extension : "." + extension;
        if (ImageExtensions.Contains(normalized)) return true;
        try
        {
            return BitmapDecoder.GetDecoderInformationEnumerator()
                .Any(codec => codec.FileExtensions.Contains(normalized, StringComparer.OrdinalIgnoreCase));
        }
        catch (COMException) { return false; }
    }

    private async Task LoadImageAsync(StorageFile file)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_token);
        deadline.CancelAfter(TimeSpan.FromSeconds(18));
        var token = deadline.Token;
        try
        {
            using var stream = await file.OpenReadAsync().AsTask(token);
            if (stream.Size == 0) throw new InvalidOperationException("This image file is empty.");
            if (stream.Size > MaxImageInput) throw new InvalidOperationException("This image exceeds the 128 MiB preview limit.");
            if (file.FileType.Equals(".svg", StringComparison.OrdinalIgnoreCase) ||
                file.FileType.Equals(".svgz", StringComparison.OrdinalIgnoreCase))
            {
                await LoadSvgAsync(stream, file.FileType.Equals(".svgz", StringComparison.OrdinalIgnoreCase), token);
                return;
            }

            BitmapDecoder? decoder = null;
            BitmapImage? bitmap = null;
            try
            {
                decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
                uint width = decoder.OrientedPixelWidth, height = decoder.OrientedPixelHeight;
                if (width == 0 || height == 0) throw new InvalidOperationException("This image has no usable size.");
                if ((ulong)width * height > MaxImagePixels)
                    throw new InvalidOperationException("This image exceeds the 100 megapixel preview limit.");
                stream.Seek(0);
                bitmap = new BitmapImage { DecodePixelType = DecodePixelType.Physical };
                if (width >= height && width > ImageLimit) bitmap.DecodePixelWidth = (int)ImageLimit;
                else if (height > ImageLimit) bitmap.DecodePixelHeight = (int)ImageLimit;
                await bitmap.SetSourceAsync(stream).AsTask(token);
            }
            catch (Exception ex) when (ex is COMException or ArgumentException or IOException)
            {
                bitmap = null;
            }
            token.ThrowIfCancellationRequested();
            if (bitmap is { PixelWidth: > 0, PixelHeight: > 0 } && decoder is not null)
            {
                ShowBitmap(bitmap);
                Report($"{decoder.OrientedPixelWidth:N0} × {decoder.OrientedPixelHeight:N0} pixels");
                return;
            }

            var executable = FindFfmpeg();
            if (executable is null)
                throw new InvalidOperationException("Windows could not decode this image. Install its Windows image codec or add a trusted FFmpeg build to Paperstand’s Tools folder or PATH.");
            var png = await DecodeStillWithFfmpegAsync(executable, stream, file.FileType, token);
            using var preview = png.AsRandomAccessStream();
            var fallback = new BitmapImage();
            await fallback.SetSourceAsync(preview).AsTask(token);
            token.ThrowIfCancellationRequested();
            ShowBitmap(fallback);
            Report($"{fallback.PixelWidth:N0} × {fallback.PixelHeight:N0} preview · FFmpeg still");
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !_token.IsCancellationRequested)
        {
            throw new TimeoutException("The image did not finish decoding within 18 seconds.");
        }
    }

    // Keep SVG local and passive. No scripts, raw CSS, external resources or DTDs.
    private static readonly HashSet<string> SvgElements = new(StringComparer.Ordinal)
    {
        "svg", "g", "defs", "symbol", "path", "rect", "circle", "ellipse", "line",
        "polyline", "polygon", "linearGradient", "radialGradient", "stop",
        "clipPath", "mask", "use", "title", "desc"
    };
    private static readonly Regex Fragment = new(@"^#[a-zA-Z0-9_.:-]+$", RegexOptions.CultureInvariant);
    private static readonly Regex LocalUrl = new(@"^url\(\s*#[a-zA-Z0-9_.:-]+\s*\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PixelLength = new(@"^\s*([0-9]+(?:\.[0-9]+)?)(?:px)?\s*$", RegexOptions.CultureInvariant);

    private async Task LoadSvgAsync(IRandomAccessStream source, bool compressed, CancellationToken token)
    {
        if (source.Size > 4 * 1024 * 1024)
            throw new InvalidOperationException("This vector image exceeds the 4 MiB source limit.");
        var document = await Task.Run(() =>
        {
            using var input = source.AsStreamForRead();
            using var compressedInput = compressed ? new GZipStream(input, CompressionMode.Decompress, leaveOpen: true) : null;
            using var reader = XmlReader.Create((Stream?)compressedInput ?? input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4 * 1024 * 1024,
                IgnoreProcessingInstructions = true, IgnoreComments = true
            });
            var safe = XDocument.Load(reader);
            var root = safe.Root;
            XNamespace svg = "http://www.w3.org/2000/svg";
            XNamespace xlink = "http://www.w3.org/1999/xlink";
            if (root?.Name != svg + "svg") throw new InvalidOperationException("This isn’t an SVG document.");
            int count = 0;
            foreach (var element in root.DescendantsAndSelf())
            {
                if ((++count & 255) == 0) token.ThrowIfCancellationRequested();
                if (count > 20000 || element.Ancestors().Take(65).Count() > 64)
                    throw new InvalidOperationException("This SVG is too complex for a safe preview.");
                if (element.Name.Namespace != svg || !SvgElements.Contains(element.Name.LocalName))
                    throw new InvalidOperationException("This SVG uses elements outside Paperstand’s passive preview support.");
                foreach (var attr in element.Attributes())
                {
                    if (attr.IsNamespaceDeclaration) continue;
                    var name = attr.Name.LocalName;
                    var value = attr.Value.Trim();
                    if ((attr.Name.Namespace != XNamespace.None && (attr.Name.Namespace != xlink || name != "href")) ||
                        name == "style" || name.StartsWith("on", StringComparison.OrdinalIgnoreCase) ||
                        (name == "href" && !Fragment.IsMatch(value)) ||
                        (value.Contains("url", StringComparison.OrdinalIgnoreCase) && !LocalUrl.IsMatch(value)) ||
                        value.Contains('\\'))
                    {
                        throw new InvalidOperationException("This SVG uses styling or references outside Paperstand’s passive preview support.");
                    }
                }
            }
            return safe;
        }, token);

        using var encoded = new MemoryStream();
        document.Save(encoded, SaveOptions.DisableFormatting);
        encoded.Position = 0;
        var rootNode = document.Root!;
        double svgWidth = GetSvgPixelLength(rootNode, "width"), svgHeight = GetSvgPixelLength(rootNode, "height");
        if (svgWidth == 0 || svgHeight == 0)
        {
            var parts = ((string?)rootNode.Attribute("viewBox"))?.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts?.Length == 4 && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewWidth) &&
                double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewHeight) &&
                double.IsFinite(viewWidth) && double.IsFinite(viewHeight) && viewWidth > 0 && viewHeight > 0)
            {
                svgWidth = viewWidth;
                svgHeight = viewHeight;
            }
            else { svgWidth = 300; svgHeight = 150; }
        }
        double ratio = ImageLimit / Math.Max(svgWidth, svgHeight);
        int width = Math.Max(1, (int)Math.Round(svgWidth * ratio)), height = Math.Max(1, (int)Math.Round(svgHeight * ratio));
        var rendering = new SvgImageSource { RasterizePixelWidth = width, RasterizePixelHeight = height };
        using var nativeStream = encoded.AsRandomAccessStream();
        var status = await rendering.SetSourceAsync(nativeStream).AsTask(token);
        token.ThrowIfCancellationRequested();
        if (status != SvgImageSourceLoadStatus.Success) throw new InvalidOperationException("Windows could not render this SVG.");
        ShowSource(rendering, width, height);
        Report("SVG · vector preview");
    }

    private static double GetSvgPixelLength(XElement node, string name)
    {
        var match = PixelLength.Match((string?)node.Attribute(name) ?? "");
        return match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double size) &&
            double.IsFinite(size) && size > 0 ? size : 0;
    }

    internal static string? FindFfmpeg()
    {
        var candidates = new List<string?>
        {
            Environment.GetEnvironmentVariable("PAPERSTAND_FFMPEG"),
            Path.Combine(AppContext.BaseDirectory, "Tools", "ffmpeg.exe")
        };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string candidate = dir.Trim().Trim('"');
            if (Path.IsPathFullyQualified(candidate) && !candidate.StartsWith(@"\\", StringComparison.Ordinal))
                candidates.Add(Path.Combine(candidate, "ffmpeg.exe"));
        }
        return candidates.FirstOrDefault(path => path is not null && Path.IsPathFullyQualified(path)
            && !path.StartsWith(@"\\", StringComparison.Ordinal) && File.Exists(path));
    }

    private static async Task<MemoryStream> DecodeStillWithFfmpegAsync(string executable, IRandomAccessStream image, string extension, CancellationToken token)
    {
        image.Seek(0);
        var startup = new ProcessStartInfo
        {
            FileName = executable, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        // Only pipe protocols are enabled. FFmpeg never sees the selected path, and cannot fetch
        // neighboring frame sequences, external media, or URLs from the input.
        foreach (var arg in new[]
        {
            "-hide_banner", "-loglevel", "error", "-nostdin", "-protocol_whitelist", "pipe",
            "-max_alloc", "268435456", "-threads", "2", "-filter_threads", "1", "-max_pixels",
            MaxImagePixels.ToString(CultureInfo.InvariantCulture), "-probesize", "8388608"
        }) startup.ArgumentList.Add(arg);

        string? singleImageCodec = extension.ToLowerInvariant() switch
        {
            ".tga" or ".targa" => "targa",
            ".tif" or ".tiff" => "tiff",
            ".exr" => "exr",
            ".psd" or ".psb" => "psd",
            ".dds" => "dds",
            ".pcx" => "pcx",
            ".dpx" => "dpx",
            ".qoi" => "qoi",
            ".sgi" or ".rgb" or ".rgba" or ".bw" => "sgi",
            ".pic" => "pictor",
            ".xbm" => "xbm",
            ".xpm" => "xpm",
            _ => null
        };
        if (singleImageCodec is not null)
        {
            // These still-image decoders can need the whole file in a single packet.
            // Framing explicitly avoids needing to give FFmpeg a seekable file path.
            foreach (var arg in new[] { "-f", "image2pipe", "-frame_size",
                image.Size.ToString(CultureInfo.InvariantCulture), "-c:v", singleImageCodec })
                startup.ArgumentList.Add(arg);
        }
        foreach (var arg in new[]
        {
            "-i", "pipe:0", "-map", "0:v:0", "-an", "-sn", "-dn", "-frames:v", "1", "-vf",
            "scale=w='min(iw,2560)':h='min(ih,2560)':force_original_aspect_ratio=decrease", "-pix_fmt", "rgba",
            "-c:v", "png", "-f", "image2pipe", "pipe:1"
        }) startup.ArgumentList.Add(arg);

        using var process = Process.Start(startup) ?? throw new InvalidOperationException("Could not launch the local FFmpeg decoder.");
        using var registration = token.Register(() => TryStop(process));
        using var inBytes = image.AsStreamForRead();
        var output = new MemoryStream();
        using var stderr = process.StandardError.BaseStream;
        // Drain stderr without keeping file-dependent content or allocating unbounded strings.
        var logTask = stderr.CopyToAsync(Stream.Null, token);
        var feedTask = FeedAsync(inBytes, process.StandardInput.BaseStream, token);
        try
        {
            var buffer = new byte[32 * 1024];
            Stream stdout = process.StandardOutput.BaseStream;
            int count;
            while ((count = await stdout.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                if (output.Length + count > MaxPreviewBytes)
                    throw new InvalidOperationException("The decoded still exceeds the 32 MiB preview limit.");
                output.Write(buffer, 0, count);
            }
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            await Task.WhenAll(feedTask, logTask).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || output.Length < 8)
                throw new InvalidOperationException("Neither Windows nor the installed FFmpeg could decode this image.");
            output.Position = 0;
            return output;
        }
        catch
        {
            TryStop(process);
            try { await Task.WhenAll(feedTask, logTask).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
            output.Dispose();
            token.ThrowIfCancellationRequested();
            throw;
        }
    }

    private static async Task FeedAsync(Stream input, Stream destination, CancellationToken token)
    {
        try { await input.CopyToAsync(destination, 64 * 1024, token).ConfigureAwait(false); }
        catch (IOException) { /* FFmpeg can finish after reading only the first frame. */ }
        finally { destination.Dispose(); }
    }

    private static void TryStop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { }
    }

}
