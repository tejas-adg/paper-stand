# Technical notes

## What runs where

| Part | Responsibility |
| --- | --- |
| `ShelfCatalog/Catalog.vb` | VB.NET sample catalog, folder state and search/filter behavior |
| `FileShelf/MainWindow.xaml.cs` | Native WinUI 3 shelf, cards, inspector and application window |
| `MediaShell.cs` / `DemoShelf.cs` | Shared local-file preview entry, picker, optional fixture shortcuts and preview lifetime |
| `MediaPlayback.cs` | LibVLCSharp, read-only file stream, video callback and UI-frame delivery, playback controls |
| `VideoPalette.cs` | Gold/plum tokens, derived shades, acrylic and slider states, high-contrast accommodations |
| `VideoPoster.cs` / `VideoReveal.cs` / `VideoPause.cs` | Duration probe, first-frame acquisition, blur levels, end/replay and paused scrubbing |
| `DocumentViews.cs` | PDF pages with Windows.Data.Pdf, native still-image decoding and bounded FFmpeg fallback |

## One path from a file to the preview

The picker, command-line argument and optional demo buttons go through `PreviewFileAsync`. Adding a file browser should amount to passing a selected local file into that same entry point. The current cards are fixtures, so they don’t enumerate a live folder or open a sample filename as though it existed. The optional `demo-shelf.json` beside the executable takes entries with `Kind` (Audio, Video, Image), `Caption` and an absolute local `Path`. Real configurations are private and ignored by Git. The demo shelf is optional.

A file goes to the PDF, image, audio or general media path. The preview rejects network paths, playlists and shortcuts, and does not rewrite, tag or copy original files. LibVLC receives a read-only stream for media. VLC callbacks deliver pixels to a protected buffer; a UI timer consumes frames into a WinUI bitmap, so decoder callbacks don’t paint controls directly. Resolution is bounded for previews. Closing the overlay cancels work and releases the decoder, stream and frame buffers. Support depends on the installed decoders, not merely the extension.

## Where the motion comes from

The video duration comes from Windows properties first, with FFmpeg’s reported duration as a fallback. The poster starts from the selected video’s own opening frame. For playback and the poster, the same uniform-fit geometry keeps an unusual aspect ratio from jumping. The two poster layers blend adjacent blur levels, with a soft scrim and a Newsreader Italic title. The animation uses smoothstep, `3t² − 2t³`, with motion disabled when Windows animations are off. Normal playback status doesn’t add a layout row.

- **First play / Play Again:** the image sharpens over 1.5 s, then playback starts. For Play Again after a scrub, the seek bar and elapsed time rewind on the same curve.
- **Natural end:** the last displayed frame blurs into a dissolve back to the opening still, and the scrubber glides to 0:00 over 1.5 s.
- **Manual pause and resume:** the current still blurs in 0.5 s. While paused, a bounded local FFmpeg worker coalesces seeks rather than queueing every pointer movement. Regular Play sharpens the selected still with the inverse half-second motion and resumes from that position. It does not silently restart the movie.
- **Fallback:** if a poster cannot be decoded promptly, the animation can be skipped while supported media still plays. DRM, remote streams, unsupported codecs and arbitrary playlists are outside this preview.

## Portability and verification

Windows is the first destination. The catalog and interaction rules are candidates to share with Chop’s Shop OS v2; WinUI/Windows image and PDF APIs are not portable. A later Linux-native edition will require its own frontend and decoder integration. Expanding the Windows browser also calls for safe filesystem operations, packaged installs, accessibility testing, broader codec tests and a testable boundary from Explorer. None of those integrations are enabled by this prototype.

On the initial Windows build we tested shelf states and filters, FLAC playback and seeking, H.264 video play/pause, JPEG XL decoding and PDF page turns. Later passes exercised video ending, replay, scrubbing and resuming both a parked frame and a newly scrubbed frame. That’s a set of tests, not a promise about every media file.
