# Guide film

Renders the narrated videos of the [user guide](../../docs/guide/README.md): one clip for each topic in `docs/guide/clips` and one full demo for each chapter in `docs/guide/walkthroughs`, except What's new, which has a single clip.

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

## Recorded clips

Newer clips are recorded from the real window instead, and come out at 2560 x 1640, twice the captured clips' size, with as many steps as the topic needs. A recording is a scene in `tests/WpfStudio.App.Tests/ShellSmokeTests.GuideScenes.cs`: it drives the shell as a reader would (opening, typing, clicking, sending) and keeps a picture of the window, open menus and lists included, after every step. The window is laid out at 1600 x 880 and drawn at twice that, so text stays sharp when the camera zooms in. Each step also records where the pointer is, whether it clicks, and which part of the window the camera should show.

```powershell
dotnet build tests/WpfStudio.App.Tests -c Debug
$env:WPFSTUDIO_GUIDE_RECORD = 'openapi,mock'    # scene names, or all
dotnet test tests/WpfStudio.App.Tests --no-build -c Debug --filter "FullyQualifiedName~LoadedShellBindsRealWorkspace"
```

Without `WPFSTUDIO_GUIDE_RECORD` that test checks the shell as usual. Recordings go to `sources/recordings`, or to the folder `WPFSTUDIO_GUIDE_OUTPUT` names. Each scene sets up what it needs off camera (importing `orders.json`, starting the mock on port 48623), so scenes can be recorded alone, and `all` records them in one session (all but `probe`, which only checks the recorder). The scenes open the practice files from a copy in the Public Documents folder, so no path of your own computer appears on screen. `WPFSTUDIO_GUIDE_PRACTICE` names another folder for that copy, so two recordings can run at once. The recording removes the copy when it ends, so it refuses a folder that it did not make: name one that does not exist yet. A scene writes `<scene>/0001.png` onward and `timeline.json`: its beats, each a caption and a spoken passage, and its steps.

`recorded.py` turns a recording into a clip. Each beat's narration is its own file, `sources/narration/recorded/<scene>/beat-00.mp3` onward, so the pace needs no pause detection: a beat lasts as long as its steps or its speech, whichever is longer, and spare time goes to the pictures that hold. The camera eases between the parts of the window each step names, zooming in up to 2.2 times; a pointer glides to each control and rings when it presses. A clip in `plan.json` with a `recording` (the scene's name) is rendered this way, with its captions taken from the beats' spoken text. Its chapter page lists one instruction for each beat after the first.

To change what a recorded clip says, edit the beat's `say` in the scene, record it again and make the beat's MP3 again. To change what it shows, edit the scene and record it again; keep the beats as they are or remake their narration.

## How a demo is made

`demos.py` chains a chapter's clips in page order. Before each one, a card naming the topic sits over the dimmed first picture of the clip while a short spoken link plays; it dissolves from the last picture of the clip before. The links are the lines of `tour.json`, spoken in `sources/narration/demos/<chapter>-<key>.mp3`, where the key is `open`, `close` or the clip the line leads into. The links are encoded with the clips' settings, and the script checks that every segment shares them, so the segments join as they are. The joined video is then compressed more than the clips (`demo_video`), because the demos repeat them and GitHub Pages publishes at most 1 GB; a demo at the recorded clips' size is compressed the most, as its text is larger. A chapter with recorded clips gets a demo at their size: its other clips are scaled up to match, and a recorded clip's sound comes from the clip itself. The MP4 gets a chapter mark for each topic.

## Narration

The narration was made with ElevenLabs text to speech: model `eleven_v4`, voice `xGUHhh2nTjMT9ipYdJSa`. A clip's prompt is its four texts from `plan.json` (the introduction and three steps), joined with ` [long pause] ` and starting with `[upbeat] `. A recorded beat's prompt, and a demo line's, is `[upbeat] ` followed by its text: the beat's `say`, or the line from `tour.json`. Generate one take of each. Some words are spelled out for the voice, such as "dot zammel" for .xaml and "C sharp" for C#.

To change what a clip says, edit its texts in `plan.json`, make a new MP3 from the prompt, save it over `sources/narration/<clip>.mp3`, and run `build.py --clips <clip>`. To change what the steps show, the step captions are in `plan.json` too, but the pictures can only be reframed within the recorded views. New screens need a new recording.

## Files

| File | Contents |
| --- | --- |
| `build.py` | Entry point |
| `render.py` | One clip from its capture and narration |
| `recorded.py` | One clip from a recording of the window and its narration, a file per beat |
| `demos.py` | One chapter's demo from its clips and spoken links |
| `geom.py` | How the captures frame their screenshots |
| `captions.py` | Caption text and timing |
| `plan.json` | For each clip: title, the three steps (screen, view, caption), each screen's height-to-width ratio, and the narration text; or, for a recorded clip, its title and scene |
| `tour.json` | For each chapter, in the guide's order: the spoken lines that open the demo, lead into each topic after the first, and close it. A chapter without them has no demo |
| `sources/` | The 8 fps captures, the recordings (`recordings/<scene>`) and the narration MP3s (Git LFS) |
