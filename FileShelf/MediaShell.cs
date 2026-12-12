using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace FileShelf;

public sealed partial class MainWindow
{
    private Grid? previewOverlay;
    private CancellationTokenSource? previewRequest;
    private MediaPlayback? playback;
    private Button? openFileButton;
    private TextBlock? previewDetail;

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".wave", ".flac", ".m4a", ".aac", ".alac", ".ogg", ".oga", ".opus", ".aif",
        ".aiff", ".aifc", ".ape", ".wv", ".wma", ".ac3", ".eac3", ".dts", ".amr", ".au", ".caf",
        ".mka", ".mp2", ".tta", ".dsf", ".dff", ".m4b", ".adts", ".spx", ".voc", ".ra", ".tak"
    };

    private static readonly HashSet<string> LinkedMedia = new(StringComparer.OrdinalIgnoreCase)
    {
        ".m3u", ".m3u8", ".pls", ".xspf", ".asx", ".mpd", ".smil", ".smi", ".url", ".lnk", ".strm",
        ".cue", ".ram", ".webloc", ".wvx", ".wax", ".ffconcat", ".nsv", ".bdmv", ".ifo"
    };

    private Button MakePreviewButton()
    {
        var button = new Button
        {
            Content = "Preview a file…", HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 8, 5),
            CornerRadius = new CornerRadius(8), Background = Brush(Plum), Foreground = Brush("FFF4E2")
        };
        ToolTipService.SetToolTip(button, "Open an audio, video, image or PDF file in Paperstand");
        button.Click += async (_, _) => await PickPreviewFile();
        return openFileButton = button;
    }

    private async Task PickPreviewFile()
    {
        if (openFileButton is { IsEnabled: false }) return;
        if (openFileButton != null) openFileButton.IsEnabled = false;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            var file = await picker.PickSingleFileAsync();
            if (file != null) await PreviewFileAsync(file);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine(e);
            ShowPreviewMessage("Paperstand could not open the file picker.", "Choose a local file and try again.");
        }
        finally { if (openFileButton != null) openFileButton.IsEnabled = true; }
    }

    internal async Task OpenArgumentAsync(string path)
    {
        try
        {
            if (!System.IO.Path.IsPathFullyQualified(path)) return;
            var file = await StorageFile.GetFileFromPathAsync(path);
            await PreviewFileAsync(file);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine(e);
            ShowPreviewMessage("File unavailable", "Paperstand couldn’t open that local file.");
        }
    }

    private async Task PreviewFileAsync(StorageFile file)
    {
        var ext = file.FileType;
        var type = file.ContentType ?? "";
        if (string.IsNullOrEmpty(file.Path) || file.Path.StartsWith(@"\\", StringComparison.Ordinal) ||
            LinkedMedia.Contains(ext))
        {
            ShowPreviewMessage(file.Name, "Choose a local media file, not a network path, shortcut or playlist.");
            return;
        }

        var isPdf = ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
                    type.Equals("application/pdf", StringComparison.OrdinalIgnoreCase);
        var isImage = type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || DocumentViews.IsImageExtension(ext);
        var isAudio = type.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) || AudioExtensions.Contains(ext);
        var isVideo = type.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
        var body = ShowPreview(file.Name, isPdf ? "PDF" : isImage ? "IMAGE" : isAudio ? "AUDIO" : isVideo ? "VIDEO" : "MEDIA", !isPdf && !isImage && !isAudio);
        var request = previewRequest!;
        var token = request.Token;
        try
        {
            if (isPdf || isImage)
            {
                body.Content = MakePreviewStatus("Opening preview…");
                var detail = previewDetail!;
                var view = await DocumentViews.CreateAsync(file, token, status => detail.Text = status);
                token.ThrowIfCancellationRequested();
                body.Content = view;
            }
            else
            {
                playback = new MediaPlayback(file, DispatcherQueue, !isAudio);
                body.Content = playback.View;
                if (!isAudio) await playback.QueueVideoPreviewAsync(file, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine(e);
            if (!token.IsCancellationRequested)
                body.Content = MakePreviewStatus(e is TimeoutException
                    ? "The decoder took too long. Try a smaller or different copy."
                    : "This file couldn’t be previewed. It may be damaged, protected, or use a format this build doesn’t support.");
        }
    }

    private static TextBlock MakePreviewStatus(string message)
    {
        var label = Label(message, 14, Dim);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(16);
        return label;
    }

    private void ShowPreviewMessage(string title, string message) => ShowPreview(title, "PREVIEW").Content = MakePreviewStatus(message);

    private ContentControl ShowPreview(string filename, string kind, bool videoStyle = false)
    {
        ClosePreview(false);
        previewRequest = new CancellationTokenSource();
        var overlay = new Grid { Background = Brush("B52F2031"), Padding = new Thickness(24) };
        previewOverlay = overlay;
        var panel = new Grid { Padding = new Thickness(17), RowSpacing = 12, MaxWidth = 1200 };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var frame = new Border
        {
            CornerRadius = new CornerRadius(16), Background = Brush(videoStyle ? "24182A" : "FFF0DB"),
            BorderBrush = Brush(videoStyle ? "614765" : "AA7F55"),
            BorderThickness = new Thickness(1), Child = panel
        };
        var heading = new Grid { ColumnSpacing = 12 };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var labels = new StackPanel { Spacing = 2 };
        labels.Children.Add(Label("PAPERSTAND  /  " + kind, 10, videoStyle ? "DFC498" : Plum, false, true, spacing: 135));
        var caption = Label(filename, 22, videoStyle ? "FFF0DB" : Ink, true, true);
        caption.MaxLines = 2;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        labels.Children.Add(caption);
        previewDetail = Label("", 11, Dim);
        labels.Children.Add(previewDetail);
        heading.Children.Add(labels);
        var close = new Button { Content = "Close preview", VerticalAlignment = VerticalAlignment.Center };
        if (videoStyle) VideoPalette.StyleButton(close);
        close.Click += (_, _) => ClosePreview();
        AutomationProperties.SetName(close, "Close preview");
        Put(heading, close, 1);
        panel.Children.Add(heading);
        var body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        Grid.SetRow(body, 1);
        panel.Children.Add(body);
        overlay.Children.Add(frame);
        overlay.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) { e.Handled = true; ClosePreview(); }
        };
        // Disable key navigation to the shelf while a preview is in front of it.
        if (Host.Children.Count > 0 && Host.Children[0] is UIElement shelf)
        {
            shelf.IsHitTestVisible = false;
            shelf.Visibility = Visibility.Collapsed;
        }
        Host.Children.Add(overlay);
        close.Loaded += (_, _) => close.Focus(FocusState.Programmatic);
        return body;
    }

    private void ClosePreview(bool returnFocus = true)
    {
        previewRequest?.Cancel();
        previewRequest?.Dispose();
        previewRequest = null;
        try { playback?.Dispose(); } catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); }
        playback = null;
        previewDetail = null;
        if (previewOverlay == null) return;
        Host.Children.Remove(previewOverlay);
        previewOverlay = null;
        if (Host.Children.Count > 0 && Host.Children[0] is UIElement shelf)
        {
            shelf.Visibility = Visibility.Visible;
            shelf.IsHitTestVisible = true;
        }
        if (returnFocus) openFileButton?.Focus(FocusState.Programmatic);
    }
}
