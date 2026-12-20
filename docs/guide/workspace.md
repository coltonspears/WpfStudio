# Workspace and navigation

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#start)

[Watch the full demo](walkthroughs/workspace.mp4) · 6 minutes · All 10 topics in one narrated video

**In this chapter**

- [Open a project and find a command](#open-a-project-and-find-a-command)
- [Jump to a method](#jump-to-a-method)
- [Return to a line](#return-to-a-line)
- [Restore tabs by workspace](#restore-tabs-by-workspace)
- [Switch window layouts](#switch-window-layouts)
- [Find and reassign shortcuts](#find-and-reassign-shortcuts)
- [Group related files](#group-related-files)
- [Preview a Markdown guide](#preview-a-markdown-guide)
- [Inspect CSV and TSV files](#inspect-csv-and-tsv-files)
- [Inspect an image and its pack URI](#inspect-an-image-and-its-pack-uri)

## Open a project and find a command

[Watch the clip](clips/start.mp4) · 32 seconds · Walkthrough · Available in 0.1.19

Open the bundled CounterApp from the Start page. The editing and testing clips use a separate Order Desk practice project. See the [exercise instructions](examples/README.md) to follow along.

1. Open MainWindow.xaml and wait for both explorers to fill in.
2. Press Ctrl+Shift+P and search for Code metrics.
3. Press Enter. The form opens without starting a calculation.

Ctrl+P starts with files. Try `MainWindow.xaml`, then `CounterViewModel.cs:12`. The prefixes `>`, `#`, `@` and `:` switch to commands, solution symbols, the current file’s declarations and a line number.

If no symbols appear yet, wait for language services to load. File lookup can work before semantic search is ready.

## Jump to a method

[Watch the clip](clips/navigation.mp4) · 26 seconds · Walkthrough · Available in 0.1.19

Find Label in a C# file without scrolling. Use the file outline to distinguish a declaration from a call with the same spelling.

1. Open OrderDesk.cs and press **Alt+Backslash** for File structure.
2. Scan the members and their signatures.
3. Type Lab after @ and press Enter to jump to Label.

Use **Alt+M** for just the current type. Switch on **A–Z** to sort names and check dimmed entries for members declared in another partial file or a base class. In XAML, click an element in the breadcrumb to select its start tag.

Use **Alt+F12** to peek at a definition without giving up your place. Esc closes the card. Editing the document also closes it.

## Return to a line

[Watch the clip](clips/bookmarks.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Use a bookmark to return to the caller after investigating a bug. The example jumps to line 14. Use the line containing Current in your copy.

1. Press Ctrl+G. Type 14 to preview the destination.
2. Accept with Enter. Press Ctrl+F2 to bookmark the line.
3. Run Show bookmarks. F8 takes you to the next mark.

Try `14:8` to target a column or `+5` to advance from the current line. Escape returns to the starting position during the preview. **Shift+F8** cycles in reverse.

For a cross-file change, open **Replace in files** with Ctrl+Shift+H and check each match in the review. For callers of a C# member, start with Ctrl+Alt+H.

## Restore tabs by workspace

[Watch the clip](clips/sessions.mp4) · 26 seconds · Walkthrough · Available in 0.1.19

Pin a reference file before you leave a branch. Save your edits first so the branch prompt can appear when you switch back.

1. Open related files and pin the tab you want to keep.
2. Find Reopen last session’s tabs to restore a saved set.
3. For one closed tab, use Alt+Shift+T instead.

The active tab comes back first. WpfStudio restores up to 40 other recent tabs in the background and reports missing files in the status bar. Right-click a tab to pin it. Pinned tabs survive group closes.

When changing Git branches, save pending edits to allow the branch prompt. Search for **Reopen this branch’s tabs** or **Keep current tabs**. A detached HEAD uses the solution’s set.

## Switch window layouts

[Watch the clip](clips/layouts.mp4) · 25 seconds · Walkthrough · Available in 0.1.19

Try Focus while writing a method. Move back to Debugging when you need the debugger panes. Save a custom arrangement before experimenting with resets.

1. Start with the explorers and Output visible.
2. Search for Apply layout. Choose Focus.
3. The panes move out of the way. Use Default to bring them back.

**View › Layout › Save layout as** keeps pane positions. **Manage layouts** lets you rename and reorder them. The first nine layouts have numbered commands. Tabs, order and splits are independent of pane positions.

If panes change as soon as you start testing or debugging, inspect **Settings › Appearance** for an automatic layout. Reapply Default if a tool is hidden.

## Find and reassign shortcuts

[Watch the clip](clips/shortcuts.mp4) · 26 seconds · Walkthrough · Available in 0.1.19

Look up Ctrl+F6 before taking it for another command. If a key seems to disagree with a menu, trust the shortcut in the command palette.

1. Press Ctrl+, and choose Keyboard shortcuts.
2. Search by command name or by the keys you remember.
3. Filter by signature. Choose Record to try a new binding.

Choose **Record** and press one combination or a sequence such as Ctrl+K, Ctrl+C. The status bar shows the first part of a sequence. **Reassign** removes a conflicting binding from its current command.

Use the reset button for one command before trying **Reset all**. The menus retain their default labels. Some editor-owned keys appear only for reference.

## Group related files

[Watch the clip](clips/nesting.mp4) · 28 seconds · Walkthrough · Requires a newer build than 0.1.19

Look for the code-behind under the view before adding a missing file. Changing the nesting rule only changes the tree.

1. In Off mode, MainWindow.xaml.cs has its own row.
2. Find File nesting and select As Visual Studio does.
3. Expand MainWindow.xaml to reach its code-behind.

A project’s DependentUpon metadata takes precedence. Look under the parent for designer files and generated code. The partial-class option also groups related partial definitions.

To create a missing file, right-click its intended project or folder and choose **Add**. Check the proposed folder and namespace before accepting.

## Preview a Markdown guide

[Watch the clip](clips/markdown.mp4) · 23 seconds · Walkthrough · Requires a newer build than 0.1.19

Open a README with a heading, a list and a fenced code block. Check a local link in the preview and use Source when you need the exact Markdown.

1. Open a Markdown file in Source mode.
2. Select Split. Compare the heading and list with the source.
3. Switch to Preview to read the formatted page.

Use local image paths when you want a document to preview offline. Remote pictures appear as links. Change the heading level and scroll the source to check how the rendered side follows.

**Ctrl+Shift+V** has a context-specific meaning in previewable documents. Use the visible Source, Split and Preview controls if your keymap or editor focus differs.

## Inspect CSV and TSV files

[Watch the clip](clips/tables.mp4) · 27 seconds · Walkthrough · Requires a newer build than 0.1.19

Use the same orders file as a table and as text. A row that looks wrong in the preview is easiest to diagnose at its delimiter in the source.

1. Open the delimited file and check its header row.
2. Choose Preview. Check the totals against the Region column.
3. Use Split and double-click a row to reach its line.

Compare order 225 across both panes. Its total should be 12.00. Make changes in Source, then return to Preview to verify that the column boundaries still line up.

If cells shift after a field containing a comma, inspect the source quotes. Check for real tabs in a TSV file. Markdown and table documents remember their viewing modes separately.

## Inspect an image and its pack URI

[Watch the clip](clips/pictures.mp4) · 31 seconds · Walkthrough · Requires a newer build than 0.1.19

Open a transparent PNG from the project. Check its dimensions before copying XAML into a view. Use the frame list for icons or multipage images.

1. Open the image tab and choose Quick look.
2. Use the checkerboard to inspect transparency. Press 1 for 100%.
3. Copy XAML or the pack URI. Press Esc to return to the tab.

Try 0 to fit the picture and 1 to inspect actual pixels. Use Ctrl+wheel to zoom and drag to pan. Select another icon size or TIFF page before copying. Use Left and Right to inspect nearby files.

An SVG opens as XML. To convert it into a reusable WPF drawing, choose **Import SVG as XAML** instead of pasting a bitmap.
