# Workspace and navigation

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#start)

[Watch the full demo](walkthroughs/workspace.mp4) · 15 minutes · All 10 topics in one narrated video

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

[Watch the clip](clips/start.mp4) · 92 seconds · Walkthrough · Available in 0.1.19

The Start page opens a solution or a project. After that, one search box finds files, places in the code and commands. The clips in this chapter use the Order Desk practice project; see the [exercise instructions](examples/README.md) to follow along, or choose **Explore the sample app** on the Start page for a smaller one.

1. On the Start page, choose Open solution or project, and pick CounterApp.csproj.
2. Expand the project in Solution Explorer for its files. WPF Explorer lists its views and assets.
3. Double-click MainWindow.xaml to open it.
4. Press Ctrl+P, or click the search box, and type a few letters of a file's name.
5. Add a colon and a number to open the file at that line: orderdesk.cs:10.
6. Start with # to find a type or a member anywhere in the project.
7. Press Ctrl+Shift+P for every command, each with its menu and its shortcut.
8. Type metrics, and choose Code metrics…
9. Ctrl+E lists the files you used last. Press Enter to go back to the one before.

The box starts with files. `>` switches to commands, `#` to the solution's symbols, `@` to the current file's declarations and `:` to a line number, and deleting the character switches back. Code metrics opens without calculating anything.

If no symbols appear yet, wait for language services to load. File lookup can work before semantic search is ready.

## Jump to a method

[Watch the clip](clips/navigation.mp4) · 91 seconds · Walkthrough · Available in 0.1.19

Find a method without scrolling: from the file's outline, from the list of a type's members, or from a call to it. Every jump can be undone with **Navigate back**.

1. The bar above the code names the type and the member the caret is in.
2. Choose Code › File structure…, Alt+\\, for everything the file declares, in order.
3. Type part of a name after the @, then press Enter: ship jumps to Ship.
4. Alt+M lists the members of this type. Those in its other file are dimmed.
5. A–Z sorts them by name. Choose Available, and its file opens there.
6. Choose Code › Navigate back, Ctrl+-, to return to where you were.
7. With the caret on a call, F12 goes to what it calls.
8. Alt+F12 peeks instead: the definition opens in a card, and you stay in place.
9. In XAML, the bar is the path of elements. Choose one to select its tag.

File structure tells a declaration from a call with the same spelling, because it lists only declarations. **Ctrl+T** searches the whole solution, and **Shift+F12** lists the uses of the name at the caret.

Editing the file under a peek card closes it. For an interface member or a partial type, the card lists every definition beside the code.

## Return to a line

[Watch the clip](clips/bookmarks.mp4) · 84 seconds · Walkthrough · Available in 0.1.19

Go straight to a line when you know its number, and bookmark the places you will come back to while you follow a problem from file to file.

1. Choose Edit › Go to line…, Ctrl+G, and type 33. The editor shows it as you type.
2. +5 counts from the caret, and 33:9 adds a column. Enter goes there; Esc goes back.
3. Choose Edit › Toggle bookmark, Ctrl+F2. A ribbon in the margin marks the line.
4. Bookmark a second place, in another file: line 10 of OrderDesk.cs.
5. Edit › Show bookmarks lists them in the Task List, each with its code.
6. Click a bookmark's label to name it.
7. F8 goes to the next bookmark, in any file. Shift+F8 goes to the one before.
8. A bookmark stays with its line: add lines above it, and it moves down.
9. The X on its row removes a bookmark. Clear all removes the rest.

Bookmarks are kept for each workspace, so they are still there after a restart. A bookmark whose file is deleted goes with it.

For a change across files, open **Replace in files** with Ctrl+Shift+H and check each match in the review. For the callers of a C# member, start with Ctrl+Alt+H.

## Restore tabs by workspace

[Watch the clip](clips/sessions.mp4) · 91 seconds · Walkthrough · Available in 0.1.19

WpfStudio keeps the tabs each solution had open, and a separate set for each Git branch. Pin the files you always want at hand.

1. Right-click a tab you keep coming back to, and choose Pin tab. It moves to the front.
2. Close all tabs closes the others, and leaves pinned tabs open.
3. Closed one too many? Reopen closed tab, Alt+Shift+T, brings back the last one.
4. Close the solution, and open it again from Recent on the Start page.
5. Its tabs come back in their order, with the one you were in at the front.
6. Branches keep their own tabs. Switch to fix-labels, here in Git changes.
7. The tabs stay until you ask: Ctrl+Shift+P, then Reopen this branch's tabs.
8. OrderDesk.cs and OrderTests.cs are back, and the pinned tab stayed.
9. Settings › Files and saving › Tabs turns either one off.

The active tab comes back first, and up to 40 others follow in the background. Files that no longer exist are left out, and the status bar says how many. **Window › Reopen last session's tabs** brings a saved set back on request.

The branch question is only asked when the branch has other tabs than the ones open now, and no tab has unsaved changes: save your edits before you switch. A detached HEAD uses the solution's set.

## Switch window layouts

[Watch the clip](clips/layouts.mp4) · 76 seconds · Walkthrough · Available in 0.1.19

Keep one arrangement of panes for writing, one for debugging and one of your own, and move between them without closing a file.

1. Choose View › Layout › Apply layout › Focus. The tool panes step aside.
2. Apply layout 1: Default, in the command palette, brings them back.
3. Arrange the panes for one kind of work: close the two on the right, and show Tests.
4. Choose View › Layout › Save layout as…, and name it Review.
5. Manage layouts… renames, deletes and reorders them. Move Review up to number 2.
6. In Settings › Appearance, let a layout switch by itself: Focus for XAML files.
7. Go to MainWindow.xaml, and the panes step aside. Go back to C#, and they return.

**Default**, **Debugging** and **Focus** are built in. The first nine layouts have numbered commands in the palette. If a tool pane goes missing, apply Default to see it again.

The Debugging layout is used while you debug, unless you choose another under **Settings › Appearance**. What you move while a layout applies by itself is kept in that layout, and the panes return as they were when it ends.

## Find and reassign shortcuts

[Watch the clip](clips/shortcuts.mp4) · 76 seconds · Walkthrough · Available in 0.1.19

Look a key up before you take it for another command. If a menu and the command palette disagree about a key, trust the palette: the menus keep the default labels.

1. Choose Tools › Settings…, Ctrl+,, then Keyboard shortcuts.
2. Search by what a command does: structure finds File structure, Alt+\\.
3. Or search by the keys: Ctrl+K lists every shortcut that starts with them.
4. Back at File structure, choose Record, and press the new keys: Ctrl+K, then Ctrl+M.
5. Now both work. The X on the old one removes it.
6. Keys that are taken say so. Ctrl+G is Go to line: Reassign moves it, Cancel leaves it.
7. Changes work at once, and the command palette shows the new keys.
8. Changed your mind? The button beside Record puts the default back.

Changes are kept in keymap.json in the data folder. Rows marked **Code editor key** belong to the editor itself and are listed for reference.

The first key of a two-key shortcut shows in the status bar while WpfStudio waits for the second. **Reassign** takes the keys away from the command that had them.

## Group related files

[Watch the clip](clips/nesting.mp4) · 69 seconds · Walkthrough · Requires a newer build than 0.1.19

Look for the code-behind under its view before you add a file that seems to be missing. Nesting only changes the tree, never the files.

1. With nesting off, every file has a row: MainWindow.xaml, then MainWindow.xaml.cs.
2. Right-click the tree, and choose File nesting › As Visual Studio does.
3. MainWindow.xaml now holds its code-behind, and appsettings.json its Development settings.
4. Also partial-class files puts Warehouse.Stock.cs under Warehouse.cs, too.
5. The filter finds nested files as well: type stock.
6. Show the active document, in the palette, selects the file you are editing.
7. The tree button turns nesting off and on. The files on disk never move.

A project's own `DependentUpon` metadata takes precedence over these rules. Designer files and generated code go under their source as well.

To create a file, right-click its project or folder and choose **Add**. Check the proposed folder and namespace before accepting.

## Preview a Markdown guide

[Watch the clip](clips/markdown.mp4) · 70 seconds · Walkthrough · Requires a newer build than 0.1.19

The practice project's Guide.md has headings, a list, a table, a code block, a note and a picture. Read it as a page, and edit it as text.

1. Source, Split and Preview, above the file, choose what you see. Choose Split.
2. The page has the headings, the list, links and code, and pictures from the project.
3. Edit the text, and the page follows, before you save.
4. Scroll the text, and the page keeps pace.
5. Double-click something on the page, and the caret goes to its text.
6. Links work: due dates goes to its heading, and OrderDesk.cs would open the file.
7. Preview shows the page alone. Ctrl+Shift+V switches between it and the text.

The page is drawn by WpfStudio itself, so it works offline. Links to the web open in your browser, and pictures from the web are shown as links.

**Ctrl+Shift+V** has this meaning only while a file with a preview has the focus; elsewhere it opens the clipboard history. Use the Source, Split and Preview buttons if your keymap differs.

## Inspect CSV and TSV files

[Watch the clip](clips/tables.mp4) · 87 seconds · Walkthrough · Requires a newer build than 0.1.19

The practice project's Orders.csv has a mistake in it. Find it in the table, and fix it in the text.

1. As text, the columns of Orders.csv don't line up, and some names hold commas.
2. Choose Preview: a row per order, and numbers to the right.
3. Quotes keep a comma inside a value: Harbour & Sons, Ltd is one cell.
4. First row is a header is a guess you can correct, for a file without one.
5. 1200 stands out among the totals. Choose Split, and double-click its row.
6. The point is missing. Type 12.00, and the table shows it.
7. A quote that is never closed gets a note under the table, with its line.
8. Tab-separated files work the same way. Stock.tsv opens in the view you used last.

The table is read-only: every change is made in the text. Select cells and press Ctrl+C to copy part of the table. The separator is worked out from the file: commas, semicolons, tabs or bars.

Markdown files and tables each remember the view you used last.

## Inspect an image and its pack URI

[Watch the clip](clips/pictures.mp4) · 91 seconds · Walkthrough · Requires a newer build than 0.1.19

Look at a picture closely, check its size and transparency, and copy the XAML that shows it. The clip uses the pictures in the practice project's Assets folder.

1. Double-click logo.png under Assets. The bar shows its size, format and file size.
2. Zoom with Ctrl+wheel or the buttons. Ctrl+1 is actual size, and Ctrl+0 fits the tab.
3. An icon holds several sizes. Open orders.ico, and choose one from the list.
4. Back at logo.png, choose Quick look. The checkerboard is what shows through.
5. Point at the picture to read a colour. A click copies it.
6. Left and Right step through the pictures in the same folder.
7. Go back to the logo, and choose Copy XAML: an Image element with its pack URI.
8. Paste it into MainWindow.xaml, and press Shift+F7 to see it in the preview.

In Quick look, press 0 to fit the picture and 1 for its actual pixels. Ctrl+wheel zooms at the pointer, and dragging moves a large picture. **Copy pack URI** copies the address alone. The picture has to belong to a loaded project to have one.

An SVG opens as XML. To make a reusable WPF drawing of it, choose **Import SVG as XAML…** in the command palette.
