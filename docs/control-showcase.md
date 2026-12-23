# Usage videos and control pages

The showcase window shows one view, or one control of its project, live and by itself. From it you take pictures, record yourself using the control, and make a narrated video of how it is used with a page to go with it. A coding agent connected to WpfStudio can do the same.

Open it with **WPF > Open view in its own window**, the button on the designer's or the split preview's toolbar, or the command palette. The project must be built, as for any preview.

## The live view

The view runs in a preview process of its own, so your designer keeps what it shows. Click, type and scroll in it as your users would. **Refresh** starts it again from the beginning.

- **What is shown** switches between the view and the controls of its project. A control is shown in a line of **sample markup**, such as `<c:RatingBar Value="3" />`, where the prefix `c` stands for the control's namespace. Change the line and choose **Show**.
- The two numbers are its size. Dragging the window's edge does not change it, so pictures come out the same every time.
- **Sample data** chooses what generated data it shows. See [sample states and values](xaml-preview-scenarios.md#sample-states-and-values).
- **Copy picture** and **Save picture…** take the view alone, at twice its size.
- **Record** makes an MP4 of what you do in the view until you stop it.

## A video from a script

**Show how it is used** holds the script: a title, a summary in Markdown, a voice, and the steps. A step says something and does one thing.

| Step | What it does |
| --- | --- |
| Just talk | Nothing but the narration |
| Point at, Click, Double-click | Moves the pointer to a part of the view and uses it |
| Type into | Types text, letter by letter |
| Select | Selects an item by its text, or by position as `#2` |
| Set | Sets a property of a part, of the control (`view`) or of its data (`data`) |
| Expand, Collapse, Scroll, Press a key | As they say. A scroll goes to `start`, `end` or a share such as `40%` |

After it did something, a step watches the view for two seconds, so that what a command brings in is in the video; with a **hold** in `usage.json` it watches for longer. A step whose part is not there yet waits for it for three seconds.

There are four ways to a script. **Draft the steps** writes one from what can be used in the view. **Use my recording** takes the steps from your last recording. **Document with the agent** has a coding agent write it. Or add the steps yourself.

**Make the video** plays the steps in a fresh view, with a pointer drawn into the picture; your own mouse is not touched. Each step lasts as long as its narration, so changing a sentence changes the timing by itself. A step whose part cannot be found or used, or whose handler fails, is marked with the reason, and the video goes on without it. When the view stops responding for half a minute, for instance because a step opened a message box, its process is ended and the window says at which step.

What you write in the window is kept in your WpfStudio profile until a video is made of it, also when you look at another control or close the window. **Discard my changes** goes back to the script of the last video.

The narration is read by a voice installed in Windows, on this computer: no text is sent anywhere and there is nothing to sign in to. **Settings > Time & language > Speech** in Windows installs more voices. Without a voice the video has captions only, and the window says so.

## What is kept

Everything goes into `docs/controls/<name>` beside the solution, where it can be committed with the code:

| File | What it is |
| --- | --- |
| `README.md` | The page: summary, video, each step with its picture, the properties and the sample markup |
| `<name>.mp4`, `<name>.vtt` | The video (1280 x 720, H.264) and its captions |
| `<name>.png`, `step-01.png`, … | A picture of the control, and one at the end of each step |
| `usage.json` | The script. **Make the video** reads it, so the video can be made again after the control changed |

Two views or controls of one name do not share a folder: the second gets a longer name, such as `MainWindow-Admin` for the one in `Admin`, or a control's full type name.

A `usage.json` that cannot be read, such as one with an unfinished edit or a merge conflict, is never written over. The window says what is wrong with it, and makes videos again once it is corrected and you press **Refresh**.

The part of the page WpfStudio writes stands between two comments, `<!-- usage: … -->` and `<!-- /usage -->`. What you write above or below them stays when the page is made again.

## With a coding agent

With the MCP server on (**Tools > Agents > MCP server…**), **Document with the agent** types a prompt into the Agents pane, for you to read and send. The agent then:

1. calls `xaml_usage_describe` for a picture of the control, the parts a step can name, its properties and the voices;
2. reads the control's source, and writes a summary, the steps and what is said in each;
3. calls `xaml_usage_video`, which makes the video and returns one picture with the end of every step, so the agent sees whether each step shows what it says, and corrects it.

An open showcase window loads what the agent made, and you can change the script and make the video again. If you are writing steps there at the time, yours stay, and only the video is shown. `xaml_usage_video` writes files, so it needs the **Control the IDE** level. See [the tools](mcp.md#wpf-views).

## Limits

- The view is a source preview: the code-behind of a view does not run, so a button whose work is in a `Click` handler does nothing. Commands and bindings work when the view's data has them, and a control's own code runs.
- What opens in a window of its own, such as a dialog, is not in the picture.
- Making videos needs Windows Media Foundation, which the N editions of Windows and Windows Server install as an optional feature.
- The same program without WPF hardware acceleration takes longer to record, but the video's timing stays right.
