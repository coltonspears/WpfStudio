# Guide film

Renders the narrated videos of the [user guide](../../docs/guide/README.md): one clip for each topic in `docs/guide/clips` and one full demo for each chapter in `docs/guide/walkthroughs`.

```powershell
python tools/guide-film/build.py                     # every clip, then every demo (about 40 minutes)
python tools/guide-film/build.py --clips http mock   # these clips, then their chapters' demos
python tools/guide-film/build.py --demos api         # only these demos, from the clips as they are
```

The script checks every clip it renders and every demo it builds, updates `clips.json`, `walkthroughs.json` and the lengths shown on the chapter pages, then runs `tools/Build-UserGuide.ps1` and its `-Check`. Intermediate files go to `artifacts/guide-film`.

## Requirements

- Windows, for the Segoe UI Semibold captions
- Python 3.13 with the packages in `requirements.txt`: `python -m pip install -r tools/guide-film/requirements.txt`
- FFmpeg 8 (`ffmpeg` and `ffprobe` on PATH) and PowerShell 7 (`pwsh`)
- Git LFS: the sources and the videos are stored with it, so run `git lfs pull` if they are pointer files
- Memory: each clip being rendered needs up to 3 GB. 16 at once (the default) fit in 64 GB; 40 did not. Lower `--workers` on a smaller machine.

## How a clip is made

The screens come from `sources/captures`: 8 fps recordings made on 2026-12-18 by a tool that no longer exists. Each holds three steps of 32 frames: an 8-frame zoom from a start view to an end view, then a still hold. `plan.json` records every view, so `render.py` rebuilds any in-between view by warping the recorded frames, coarse to fine, and draws the clip at 60 fps.

The narration sets the pace. `render.py` finds the three step pauses in `sources/narration/<clip>.mp3`, starts each zoom just before its step is spoken, and fails if the pauses are not clear or fall far from where the text says they should. Captions are the narration text, written back the way the guide writes it (`captions.py`: "Control, Shift, P" becomes Ctrl+Shift+P, "zammel" becomes XAML) and timed by length within each spoken segment.

## How a demo is made

`demos.py` chains a chapter's clips in page order. Before each one, a card naming the topic sits over the dimmed first picture of the clip while a short spoken link plays; it dissolves from the last picture of the clip before. The links are the lines of `tour.json`, spoken in `sources/narration/demos/<chapter>-<key>.mp3`, where the key is `open`, `close` or the clip the line leads into. The demo copies the clips' video unchanged, so links are encoded with the clips' settings, and the script checks that every segment shares them. The MP4 gets a chapter mark for each topic.

## Narration

The narration was made with ElevenLabs text to speech: model `eleven_v4`, voice `xGUHhh2nTjMT9ipYdJSa`. A clip's prompt is its four texts from `plan.json` (the introduction and three steps), joined with ` [long pause] ` and starting with `[upbeat] `. A demo line's prompt is `[upbeat] ` followed by the line from `tour.json`. Some words are spelled out for the voice, such as "dot zammel" for .xaml and "C sharp" for C#.

To change what a clip says, edit its texts in `plan.json`, make a new MP3 from the prompt, save it over `sources/narration/<clip>.mp3`, and run `build.py --clips <clip>`. To change what the steps show, the step captions are in `plan.json` too, but the pictures can only be reframed within the recorded views. New screens need a new recording.

## Files

| File | Contents |
| --- | --- |
| `build.py` | Entry point |
| `render.py` | One clip from its capture and narration |
| `demos.py` | One chapter's demo from its clips and spoken links |
| `geom.py` | How the captures frame their screenshots |
| `captions.py` | Caption text and timing |
| `plan.json` | For each clip: title, the three steps (screen, view, caption), each screen's height-to-width ratio, and the narration text |
| `tour.json` | For each chapter: the spoken lines that open the demo, lead into each topic after the first, and close it |
| `sources/` | The 8 fps captures and the narration MP3s (Git LFS) |
