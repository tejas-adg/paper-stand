![Paper Stand: A plum-and-gold bookshelf with file covers, a video preview, and a waving paper helper.](docs/art/readme-banner.png)

*Meet Folio, Paper Stand's little folded-page companion. They keep watch over the shelf and wave hello from beside the video player.*

# Paper Stand

A little bookstore for the files you keep. **Current prototype: v0.0.2.**

Paper Stand is a Windows file-browser and media-preview prototype inspired by the tactile feel of iOS Newsstand. Files wear covers you can recognize, folders show whether they’re open or empty, and a video comes into focus before it starts. The public project is **Paper Stand**; the current Windows executable and window are labeled **Paperstand**.

### Where it stands

- The home shelf uses a sample collection. Search, filters, the inspector and all four folder states work on that collection.
- **Preview a file…** opens a real local file you pick, without changing it. Video is the first polished interaction: stable framing, a first-frame poster, pause and resume transitions, paused scrubbing and a distinct replay.
- Audio, image and PDF previews are working prototype features. The audio player and image viewer are still early; animated images currently display a still.
- Paper Stand does not scan your drives, register file associations, replace Windows File Explorer or install itself as a shell.

### Where it’s going

The next step is a real directory browser that sends any **supported** local video directly through the same player as the file picker, without special cases for demos. After that, the goal is a standalone alternative or add-on to File Explorer on supported Windows versions. Compatibility, packaging and integration are future work, not features of this build.

Paper Stand is also planned as the file manager included with [Chop’s Shop Operating System v2](https://github.com/tejas-adg/chops-shop/wiki/Roadmap-to-v2). The v2 project has a Linux desktop target. Its edition will need a Linux frontend and media adapters; this WinUI build is the Windows starting point, not an already integrated Linux app.

### Build the Windows prototype

Use an x64 Windows development machine with the **.NET 11 SDK**, Windows SDK **10.0.26100** build tooling and the **Windows App SDK 1.8 runtime** for this unpackaged WinUI 3 app. The first version was validated on Windows 11 x64; older Windows builds and ARM64 are not verified.

```powershell
dotnet build .\FileShelf\FileShelf.csproj -c Release
& .\FileShelf\bin\Release\net11.0-windows10.0.26100.0\win-x64\Paperstand.exe
```

The shelf opens without media files. For audio and video, install the x64 desktop VLC from [VideoLAN](https://www.videolan.org/vlc/) in its default Program Files location. Provide a trusted [FFmpeg](https://ffmpeg.org/download.html) on PATH or at `Tools\ffmpeg.exe` beside the executable for video posters and broader still-image support. VLC and FFmpeg binaries are not included. Container or filename support is not a guarantee that a particular codec combination, DRM-protected file, stream or playlist will play.

[Technical notes](docs/Technical-Notes.md) · [Build chronicle](docs/Build-Chronicle.md) · [Wiki](https://github.com/tejas-adg/paper-stand/wiki) · [Credits](docs/Credits.md)

### The stand today

**Home shelf**

![Paper Stand’s sample cover shelf with four distinct folder states](docs/screenshots/home.png)

**Video player**

![Paper Stand’s gold-and-plum player showing a blurred Big Buck Bunny frame](docs/screenshots/video-player.png)

*Video still: [Big Buck Bunny](https://peach.blender.org/), © 2008 Blender Foundation / www.bigbuckbunny.org, [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). Shown as the blurred opening of a short, silent excerpt inside Paper Stand. The clip is not bundled.*
