# From a cover shelf to a video player

Paper Stand started with a question: what would a file browser feel like if opening it were a little more like walking up to a newsstand? A file could have a cover worth recognizing, and a folder could show what was inside before you opened it. This is the story of the Windows prototype and the video experience we’re keeping as its first media baseline.

## 1. The shelf came first

The first build was about the view from the front of the stand. We gave the sample files magazine covers and built four folder illustrations: closed and empty, closed and full, open and empty, open and full. Opening a folder brings its papers forward; the inspector explains what changed. The shelf had fictional contents so we could work on the look without touching anybody’s files.

Two sheets on a small gold shelf against plum became the Paperstand icon. It had to read at taskbar size, so the same mark became a multi-size Windows icon for the launcher, taskbar and window. That pass left the shelf artwork in place.

## 2. The files opened inside the stand

The first media pass added audio, video, still images and PDFs in one overlay. Three optional demo shortcuts made the difference easy to feel: a track you could seek in, a clip you could pause, and a still you could inspect. The buttons opened existing files without rewriting them. For any other supported local file, the picker went through the same preview path.

We checked FLAC playback and seeking, H.264 video playback and pause, JPEG XL still-image decoding, and PDF page turns. Animated images still show one frame. Audio and image previews are enabled, but their design isn’t polished to the same level as video. Those passes are still to come.

## 3. Plum around the player, quieter gold inside

At first the brighter color was on the surround. We moved the quieter gold inside the deeper plum frame and darkened it a little further. Plum became the color of the seek and volume controls and the labels directly on the gold surface. Play and Close preview got bright gold text on rounded plum acrylic. The shades derive from the same two base colors, rather than being picked separately for each state.

Play moved to the horizontal center of the card. Volume came inward and sits just to the right of Play, with a gap based on the button’s padding. The regular Play button stays in that spot when the end-screen Play Again button is also visible.

## 4. The picture stops jumping

The opening screen used to be a flat color with a play glyph. Now it starts with a blurred still from the actual video, labeled **Video Preview** in Newsreader Italic. The glyph and the “Ready” prompt went away. The media’s duration appears before playback when available, with elapsed time and total runtime on opposite sides of the seek bar.

At first the playback helper text still came and went, resizing the picture when you pressed Play or Pause. We removed that status row. Then we found a subtler jump: a 16:9 crop was being swapped for a 3:2 playback image. Both surfaces now fit the same video uniformly in the same space. Press Play and the title fades while that same image sharpens over 1.5 seconds. Playback waits for the reveal to finish.

## 5. An ending, a pause, and a replay

At the end, the last frame blurs and dissolves back to the blurred opening frame over 1.5 seconds. The seek bar sweeps back to 0:00. The overlay says **Video Paused**, with a small **Play Again** button. Regular **Play** stays visible. If you scrub on the end screen and choose Play Again, the slider glides back to zero in sync with the existing reveal, instead of snapping there. Regular Play can start from the selected position.

A manual pause is different from reaching the end. It keeps the current frame and softens it over half a second. If you drag the seek bar, the blurred image follows the selected time, including 0:00. Fast scrubbing favors recent positions rather than lining up every intermediate request. Our last correction gave resume the exact reverse of the pause effect: the paused label fades and the selected frame sharpens over half a second, then playback continues. We verified it both with and without scrubbing.

## What we’re keeping, and what comes next

The video experience is the first interaction we’re locking in. The next job is a real file browser that uses the same player for any supported file, not just a demo. Audio and image previews work, but are still being shaped. PDF is a first-pass preview. The shelf is not yet a live filesystem view, and nothing has been registered as a replacement for Explorer.

The standalone Windows roadmap and the planned Chop’s Shop OS v2 edition share an idea of what the browser should feel like. The Windows implementation won’t run on Linux unchanged. The Linux edition needs its own frontend and media adapters.

## The stand at v0.0.2

**Home shelf.** Four cover files and all four folder states in the sample collection.

![Paper Stand home showing the cover shelf and four folder states](screenshots/home.png)

**Video player.** The first-frame poster, fixed preview area, and centered plum-and-gold transport.

![Paper Stand player showing the blurred Big Buck Bunny poster](screenshots/video-player.png)

*Video still: [Big Buck Bunny](https://peach.blender.org/), © 2008 Blender Foundation / www.bigbuckbunny.org, [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). Cropped to an excerpt in time and shown with Paper Stand’s blur; no audio or movie file is bundled. See [Credits](Credits.md).*
