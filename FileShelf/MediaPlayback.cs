using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using LibVLCSharp.Shared;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace FileShelf;

/// <summary>Manually started local VLC preview. Construct and dispose on the UI thread.</summary>
internal sealed partial class MediaPlayback : IDisposable
{
    private const int MaxWidth = 1280;
    private const int MaxHeight = 720;
    private static readonly Lazy<bool> VlcReady = new(InitializeVlc);
    private static readonly HashSet<string> PlaylistExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".m3u", ".m3u8", ".pls", ".asx", ".wax", ".wvx", ".xspf", ".wpl", ".mpd", ".ism",
        ".smil", ".smi", ".strm", ".cue", ".url", ".lnk", ".ram", ".sdp", ".vlc",
    };

    private readonly string _path;
    private readonly bool _video;
    private readonly DispatcherQueueTimer _timer;
    private readonly Button _play;
    private readonly Slider _seek;
    private readonly Slider _volume;
    private readonly TextBlock _status;
    private readonly Border? _videoError;
    private readonly TextBlock _clock;
    private readonly TextBlock? _endClock;
    private readonly Image? _poster;
    private readonly Border? _posterScrim;
    private long _durationMetadata;
    private readonly TextBlock _placeholder;
    private readonly StackPanel? _posterCaption;
    private readonly Button? _playAgain;
    private readonly Image _image;
    private readonly Border _videoWell;
    private readonly RowDefinition _pictureRow;
    private readonly object _frameGate = new();
    private readonly MediaPlayer.LibVLCVideoFormatCb _formatCallback;

    private readonly MediaPlayer.LibVLCVideoLockCb _lockCallback;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _displayCallback;
    private readonly Dictionary<IntPtr, FrameBuffer> _nativeBuffers = new();
    private FrameBuffer? _latestFrame;
    private WriteableBitmap? _bitmap;
    private byte[]? _packed;
    private FileStream? _stream;
    private StreamMediaInput? _input;
    private LibVLC? _vlc;
    private MediaPlayer? _player;
    private Media? _media;
    private bool _updatingSeek;
    private long _seekBlockedUntil;
    private bool _audioOnly;
    private bool _disposed;
    private bool _sawOutput;

    public FrameworkElement View { get; }

    public MediaPlayback(StorageFile file, DispatcherQueue dispatcher, bool isVideo)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _path = file.Path;
        _video = isVideo;
        _formatCallback = OpenFrameBuffer;

        _lockCallback = LockFrame;
        _displayCallback = PresentFrame;

        var layout = new Grid { RowSpacing = 12 };
        _pictureRow = new RowDefinition
        {
            Height = isVideo ? new GridLength(1, GridUnitType.Star) : GridLength.Auto,
        };
        layout.RowDefinitions.Add(_pictureRow);
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var body = new StackPanel { Spacing = 8 };
        layout.Children.Add(body);
        Grid.SetRow(body, 1);

        _placeholder = new TextBlock
        {
            Text = isVideo ? "Video Preview" : "Audio preview",
            FontSize = isVideo ? 44 : 21,
            Opacity = 0.9,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _image = new Image { Stretch = Stretch.Uniform };
        var picture = new Grid();
        if (isVideo)
        {
            _poster = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
            _posterNext = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _posterScrim = new Border { Background = VideoBrush(0x7824182A), IsHitTestVisible = false };
            _placeholder.FontFamily = new FontFamily("ms-appx:///Assets/Newsreader-Italic.ttf#Newsreader");
            _placeholder.FontStyle = Windows.UI.Text.FontStyle.Italic;
            _placeholder.Foreground = VideoBrush(0xFFFFF0DB);
            picture.Children.Add(_poster);
            picture.Children.Add(_posterNext);
            picture.Children.Add(_posterScrim);
        }
        if (isVideo)
        {
            _placeholder.HorizontalAlignment = HorizontalAlignment.Center;
            _playAgain = new Button
            {
                Content = "Play Again", FontSize = 12, Padding = new Thickness(11, 4, 11, 4),
                HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed
            };
            VideoPalette.StyleButton(_playAgain);
            _playAgain.Click += PlayClicked;
            _posterCaption = new StackPanel
            {
                Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _posterCaption.Children.Add(_placeholder);
            _posterCaption.Children.Add(_playAgain);
            picture.Children.Add(_posterCaption);
        }
        else picture.Children.Add(_placeholder);
        picture.Children.Add(_image);
        _videoWell = new Border
        {
            Height = isVideo ? double.NaN : 72,
            MinHeight = 72,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x2D, 0x20, 0x33)),
            CornerRadius = new CornerRadius(8),
            Child = picture,
        };
        layout.Children.Add(_videoWell);

        _seek = new Slider { Minimum = 0, Maximum = 100, IsEnabled = false, StepFrequency = 0.1 };
        AutomationProperties.SetName(_seek, "Seek through media");
        _seek.ValueChanged += SeekChanged;
        _clock = new TextBlock { Text = isVideo ? "0:00" : "0:00 / -", Opacity = 0.85,
            VerticalAlignment = VerticalAlignment.Center };
        if (isVideo)
        {
            _clock.Foreground = VideoPalette.Ink();
            _clock.Opacity = 1;
            VideoPalette.StyleSlider(_seek);
            _endClock = new TextBlock { Text = "\u2014", Foreground = VideoPalette.Ink(),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            AutomationProperties.SetName(_clock, "Elapsed time");
            AutomationProperties.SetName(_endClock, "Video duration");
            var seekRow = new Grid { ColumnSpacing = 10 };
            seekRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 37 });
            seekRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            seekRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 37 });
            Grid.SetColumn(_seek, 1);
            Grid.SetColumn(_endClock, 2);
            seekRow.Children.Add(_clock);
            seekRow.Children.Add(_seek);
            seekRow.Children.Add(_endClock);
            body.Children.Add(seekRow);
        }
        else body.Children.Add(_seek);

        _play = new Button { Content = "Play", MinWidth = 68 };
        _play.Click += PlayClicked;
        _volume = new Slider { Minimum = 0, Maximum = 100, Value = 80, Width = 87 };
        AutomationProperties.SetName(_volume, "Playback volume");
        _volume.ValueChanged += VolumeChanged;
        if (isVideo)
        {
            VideoPalette.StyleButton(_play);
            VideoPalette.StyleSlider(_volume);
        }
        var volumeGroup = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var volumeLabel = new TextBlock
        {
            Text = "Vol",
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = isVideo ? 1 : 0.75,
        };
        if (isVideo) volumeLabel.Foreground = VideoPalette.Ink();
        volumeGroup.Children.Add(volumeLabel);
        volumeGroup.Children.Add(_volume);

        var transport = new Grid { ColumnSpacing = 5 };
        if (isVideo)
        {
            // Equal-width outer columns keep the fixed-width Play/Pause button truly centered.
            transport.ColumnSpacing = 0;
            transport.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            transport.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            transport.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _play.Width = 72;
            _play.Padding = new Thickness(12, 5, 12, 5);
            Grid.SetColumn(_play, 1);
            Grid.SetColumn(volumeGroup, 2);
            volumeGroup.Margin = new Thickness(_play.Padding.Right * 1.75, 0, 0, 0);
            volumeGroup.HorizontalAlignment = HorizontalAlignment.Left;
            // On a narrow window give volume enough room without displacing the centered button.
            transport.SizeChanged += (_, e) =>
            {
                _volume.Width = Math.Clamp((e.NewSize.Width - _play.Width) / 2 - 48, 36, 87);
                var narrow = e.NewSize.Width < 260;
                if (transport.RowDefinitions.Count == 0)
                {
                    transport.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    transport.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                Grid.SetRow(volumeGroup, narrow ? 1 : 0);
                Grid.SetColumn(volumeGroup, narrow ? 0 : 2);
                Grid.SetColumnSpan(volumeGroup, narrow ? 3 : 1);
                volumeGroup.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                volumeGroup.Margin = new Thickness(narrow ? 0 : _play.Padding.Right * 1.75, 0, 0, 0);
            };
        }
        else
        {
            transport.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            transport.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(volumeGroup, 1);
            volumeGroup.HorizontalAlignment = HorizontalAlignment.Right;
        }
        transport.Children.Add(_play);
        transport.Children.Add(volumeGroup);
        body.Children.Add(transport);

        if (!isVideo) body.Children.Add(_clock);
        _status = new TextBlock { Text = isVideo ? "" : "Ready. Press Play to start.", Visibility = isVideo ? Visibility.Collapsed : Visibility.Visible, TextWrapping = TextWrapping.Wrap };
        if (isVideo)
        {
            _status.Foreground = VideoBrush(0xFFFFF0DB);
            _videoError = new Border
            {
                Background = VideoBrush(0xF024182A), Child = _status,
                CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(16), MaxWidth = 480,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };
            picture.Children.Add(_videoError);
        }
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        if (!isVideo) body.Children.Add(_status);
        View = new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(12),
            Background = isVideo ? VideoPalette.Card() : VideoBrush(0xC0271B2C),
            RequestedTheme = ElementTheme.Dark,
            Child = layout,
            VerticalAlignment = isVideo ? VerticalAlignment.Stretch : VerticalAlignment.Top,
        };
        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(25);
        _timer.Tick += Tick;
    }

    private static bool InitializeVlc()
    {
        var candidate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC");
        if (!File.Exists(Path.Combine(candidate, "libvlc.dll")) || !Directory.Exists(Path.Combine(candidate, "plugins")))
            throw new InvalidOperationException("The 64-bit VLC desktop installation is missing. Install VLC to play audio and video here.");
        Core.Initialize(candidate);
        return true;
    }

    private async void PlayClicked(object sender, RoutedEventArgs args)
    {
        if (_disposed || _outroCancellation is not null || _manualResumeCancellation is not null) return;
        if (_revealCancellation is { } pendingReveal) { pendingReveal.Cancel(); return; }
        if (_videoError is not null) _videoError.Visibility = Visibility.Collapsed;
        try
        {
            if (_player is null)
            {
                var startAt = _showingReplay && _pauseTargetMs > 0 &&
                    !ReferenceEquals(sender, _playAgain) ? _pauseTargetMs : 0;
                CancelScrub();
                if (_video && startAt == 0)
                {
                    using var reveal = new CancellationTokenSource();
                    _revealCancellation = reveal;
                    _play.Content = "Pause";
                    var rewindFrom = _showingReplay ? _seek.Value : 0;
                    var rewindTime = _pauseTargetMs;
                    var scrubbedPoster = _poster?.Source;
                    if (_showingReplay)
                    {
                        _seek.IsEnabled = false;
                        ResetPosterReveal();
                    }
                    try { await RevealFirstFrameAsync(reveal.Token, rewindFrom); }
                    catch (OperationCanceledException) when (!_disposed && _showingReplay)
                    {
                        SetReplaySeekPosition(rewindFrom);
                        _pauseTargetMs = rewindTime;
                        ResetPosterReveal();
                        if (_poster is not null) _poster.Source = scrubbedPoster;
                        _seek.IsEnabled = _durationMetadata > 0;
                        _play.Content = "Play";
                        return;
                    }
                    finally { _revealCancellation = null; }
                    if (_disposed) return;
                }
                OpenPlayer(startAt);
                _pauseTargetMs = 0;
                if (_showingReplay)
                {
                    _showingReplay = false;
                    SetTransportAvailable(true);
                    _play.Focus(FocusState.Programmatic);
                }
                return;
            }
            if (_manualVideoPaused)
                await ResumeVideoAsync();
            else if (_player.State is VLCState.Opening or VLCState.Buffering or VLCState.Playing)
            {
                if (_video && !_audioOnly && _bitmap is not null)
                    await PauseVideoAsync();
                else _player.SetPause(true);
            }
            else if (_player.State == VLCState.Paused)
                _player.SetPause(false);
            else
            {
                SetStatus("Opening media.");
                _play.Content = "Pause";
                if (!_player.Play()) throw new InvalidOperationException("VLC couldn't start this media.");
                _timer.Start();
            }
        }
        catch (OperationCanceledException)
        {
            if (!_disposed) { ResetPosterReveal(); _play.Content = "Play"; }
        }
        catch (Exception ex)
        {
            ReleasePlayer();
            SetStatus(ex is InvalidOperationException
                ? ex.Message
                : "Couldn't open this local media file. It may be unavailable, damaged, or unsupported.", isError: true);
            _play.Content = "Play";
        }
    }

    private void OpenPlayer(long startAt = 0)
    {
        ValidatePath(_path);
        _ = VlcReady.Value;
        _stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        RejectPlaylistContent(_stream);
        _input = new StreamMediaInput(_stream);
        _vlc = new LibVLC("--no-video-title-show", "--no-osd", "--no-metadata-network-access",
            "--no-sub-autodetect-file", "--no-lua");
        _player = new MediaPlayer(_vlc);
        _media = new Media(_vlc, _input);
        if (_video)
        {
            _player.SetVideoFormatCallbacks(_formatCallback, null);
            _player.SetVideoCallbacks(_lockCallback, null, _displayCallback);
        }
        else
            _media.AddOption(":no-video");
        if (startAt > 0)
            _media.AddOption(":start-time=" + (startAt / 1000.0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
        _player.Media = _media;
        _sawOutput = false;
        _audioOnly = false;
        _player.Volume = (int)_volume.Value;
        SetStatus("Opening media.");
        _play.Content = "Pause";
        if (!_player.Play())
            throw new InvalidOperationException("VLC couldn't start this media.");
        _timer.Start();
    }

    private static void ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
            || path.StartsWith(@"\\", StringComparison.Ordinal)
            || new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network)
            throw new InvalidOperationException("Choose a local media file. Network shares and streaming URLs aren't opened here.");
        if (PlaylistExtensions.Contains(Path.GetExtension(path)))
            throw new InvalidOperationException("Open a media file directly. Playlists, shortcuts, and streaming manifests aren't opened here.");
    }

    private static void RejectPlaylistContent(FileStream stream)
    {
        Span<byte> header = stackalloc byte[4096];
        var used = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        if (used == 0) throw new InvalidOperationException("This media file is empty.");
        var bytes = header[..used];
        string? candidate = null;
        if (bytes.StartsWith(new byte[] { 0xff, 0xfe }))
            candidate = Encoding.Unicode.GetString(bytes[2..]);
        else if (bytes.StartsWith(new byte[] { 0xfe, 0xff }))
            candidate = Encoding.BigEndianUnicode.GetString(bytes[2..]);
        else if (bytes.IndexOf((byte)0) < 0)
            candidate = Encoding.UTF8.GetString(bytes);
        if (candidate is not null)
        {
            var text = candidate.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (text.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("[playlist]", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("[internetshortcut]", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("<", StringComparison.Ordinal)
                || Uri.TryCreate(text.Split('\n', 2)[0].Trim(), UriKind.Absolute, out _)
                || (used < header.Length && !text.Contains('\uFFFD')
                    && text.All(c => !char.IsControl(c) || char.IsWhiteSpace(c))))
                throw new InvalidOperationException("This looks like a playlist, shortcut, or streaming manifest rather than a local media file.");
        }
    }

    private void VolumeChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (_player is { } player) player.Volume = (int)args.NewValue;
    }

    private void SeekChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (_updatingSeek) return;
        if ((_manualVideoPaused || _showingReplay) && _durationMetadata > 0)
        {
            QueuePausedScrub((long)(_durationMetadata * args.NewValue / 100.0));
            return;
        }
        if (_player is { IsSeekable: true, Length: > 0 } player)
        {
            _seekBlockedUntil = Environment.TickCount64 + 500;
            player.Position = (float)(args.NewValue / 100.0);
        }
    }

    private void Tick(DispatcherQueueTimer timer, object args)
    {
        if (_disposed || _player is not { } player) return;
        if (_manualVideoPaused) return;
        DrawFrame();
        var state = player.State;
        _play.Content = state is VLCState.Playing or VLCState.Opening or VLCState.Buffering ? "Pause" : "Play";
        if (state == VLCState.Error)
        {
            ReleasePlayer();
            SetStatus("VLC couldn't play this file. The file may be unavailable, damaged, or unsupported.", isError: true);
            return;
        }
        var length = player.Length;
        if (_video && length > 0) _durationMetadata = length;
        if (_video && state == VLCState.Ended && _sawOutput)
        {
            if (length > 0) _durationMetadata = length;
            _ = ReturnToPosterAsync();
            return;
        }
        var time = Math.Max(0, player.Time);
        _seek.IsEnabled = player.IsSeekable && length > 0;
        UpdateClock(time, length > 0 ? length : _durationMetadata);
        if (Environment.TickCount64 >= _seekBlockedUntil)
        {
            _updatingSeek = true;
            _seek.Value = length > 0 ? Math.Clamp(100.0 * time / length, 0, 100) : 0;
            _updatingSeek = false;
        }
        if (_video && !_audioOnly && !_sawOutput && state == VLCState.Playing && time > 1200 && player.VideoTrackCount == 0)
        {
            _audioOnly = true;
            _placeholder.Text = "Audio preview";
            _videoWell.Height = 72;
            _pictureRow.Height = GridLength.Auto;
        }
        SetStatus(state switch
        {
            VLCState.Playing => "Playing",
            VLCState.Paused => "Paused",
            VLCState.Ended => "Finished. Press Play to listen or watch again.",
            VLCState.Opening or VLCState.Buffering => "Opening media.",
            _ => _video ? "" : "Ready. Press Play to start.",
        });
        if (state is VLCState.Ended or VLCState.Stopped) _timer.Stop();
    }

    private void SetStatus(string value, bool isError = false)
    {
        if (_video && !isError) return;
        if (_status.Text != value) _status.Text = value;
        if (_videoError is not null)
        {
            _status.Visibility = Visibility.Visible;
            _videoError.Visibility = Visibility.Visible;
        }
    }

    private static string FormatTime(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        return time.TotalHours < 1 ? time.ToString(@"m\:ss") : $"{(int)time.TotalHours}:{time.Minutes:D2}:{time.Seconds:D2}";
    }

    private uint OpenFrameBuffer(ref IntPtr id, IntPtr fourcc, ref uint width, ref uint height,
        ref uint pitch, ref uint lines)
    {
        try
        {
            if (width == 0 || height == 0) return 0;
            var scale = Math.Min(1.0, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
            width = (uint)Math.Max(1, (int)(width * scale));
            height = (uint)Math.Max(1, (int)(height * scale));
            // VLC requires aligned pixel planes, pitch, and line count.
            pitch = (width * 4 + 31) & ~31u;
            lines = (height + 31) & ~31u;
            Marshal.Copy(new byte[] { (byte)'R', (byte)'V', (byte)'3', (byte)'2' }, 0, fourcc, 4);
            lock (_frameGate) if (_nativeBuffers.Count >= 12) return 0;
            var frame = new FrameBuffer((int)width, (int)height, (int)pitch, (int)lines);
            id = frame.Aligned;
            lock (_frameGate) _nativeBuffers.Add(id, frame);
            return 1;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Video setup failed: {ex.Message}");
            return 0;
        }
    }

    private static IntPtr LockFrame(IntPtr id, IntPtr planes)
    {
        Marshal.WriteIntPtr(planes, id);
        return id;
    }

    private void PresentFrame(IntPtr id, IntPtr picture)
    {
        lock (_frameGate)
        {
            if (!_nativeBuffers.TryGetValue(id, out var frame)) return;
            Marshal.Copy(picture, frame.Pixels, 0, frame.Pixels.Length);
            _latestFrame = frame;
        }
    }

    private void DrawFrame()
    {
        FrameBuffer frame;
        lock (_frameGate)
        {
            if (_latestFrame is not { } latest) return;
            frame = latest;
            _latestFrame = null;
            if (_packed is null || _packed.Length != frame.Width * frame.Height * 4)
                _packed = new byte[frame.Width * frame.Height * 4];
            var dest = MemoryMarshal.Cast<byte, int>(_packed);
            for (var y = 0; y < frame.Height; y++)
            {
                var srcRow = y * frame.Stride;
                var dstRow = y * frame.Width;
                for (var x = 0; x < frame.Width; x++)
                    dest[dstRow + x] = frame.Pixels[srcRow + x] | unchecked((int)0xff000000);
            }
        }
        if (_bitmap is null || _bitmap.PixelWidth != frame.Width || _bitmap.PixelHeight != frame.Height)
            _bitmap = new WriteableBitmap(frame.Width, frame.Height);
        using (var dest = _bitmap.PixelBuffer.AsStream())
            dest.Write(_packed!, 0, _packed!.Length);
        _bitmap.Invalidate();
        if (!ReferenceEquals(_image.Source, _bitmap)) _image.Source = _bitmap;
        _sawOutput = true;
        _placeholder.Visibility = Visibility.Collapsed;
        if (_poster != null) _poster.Visibility = Visibility.Collapsed;
        if (_posterScrim != null) _posterScrim.Visibility = Visibility.Collapsed;
        if (_posterCaption != null) _posterCaption.Visibility = Visibility.Collapsed;
        if (_video && _audioOnly)
        {
            _audioOnly = false;
            _pictureRow.Height = new GridLength(1, GridUnitType.Star);
            _videoWell.Height = double.NaN;
        }
    }

    private sealed class FrameBuffer
    {
        public FrameBuffer(int width, int height, int pitch, int lines)
        {
            Width = width;
            Height = height;
            Stride = pitch / 4;
            Pixels = new int[Stride * height];
            Allocation = Marshal.AllocHGlobal(pitch * lines + 31);
            Aligned = (IntPtr)((Allocation.ToInt64() + 31) & ~31L);
        }
        public int Width { get; }
        public int Height { get; }
        public int Stride { get; }
        public int[] Pixels { get; }
        public IntPtr Allocation { get; }
        public IntPtr Aligned { get; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _revealCancellation?.Cancel();
        _outroCancellation?.Cancel();
        if (_playAgain is not null) _playAgain.Click -= PlayClicked;
        _timer.Tick -= Tick;
        _play.Click -= PlayClicked;
        _seek.ValueChanged -= SeekChanged;
        _volume.ValueChanged -= VolumeChanged;
        ReleasePlayer();
    }

    private void ReleasePlayer()
    {
        CancelScrub();
        _manualPauseCancellation?.Cancel();
        _manualResumeCancellation?.Cancel();
        _manualPauseLevels = null;
        _manualVideoPaused = false;
        _timer.Stop();
        // Stop drains VLC's native video and input callbacks before freeing frames or closing the file.
        _player?.Stop();
        _player?.Dispose();
        _player = null;
        _media?.Dispose();
        _media = null;
        _input?.Dispose();
        _input = null;
        _stream?.Dispose();
        _stream = null;
        _vlc?.Dispose();
        _vlc = null;
        lock (_frameGate)
        {
            foreach (var frame in _nativeBuffers.Values) Marshal.FreeHGlobal(frame.Allocation);
            _nativeBuffers.Clear();
            _latestFrame = null;
        }
        _image.Source = null;
        _bitmap = null;
        _packed = null;
        _placeholder.Visibility = Visibility.Visible;
        ResetPosterReveal();
        _seek.IsEnabled = false;
        UpdateClock(0, _durationMetadata);
    }
}
