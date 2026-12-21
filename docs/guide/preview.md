# Preview and live inspection

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#split)

[Watch the full demo](walkthroughs/preview.mp4) · 6 minutes · All 10 topics in one narrated video

**In this chapter**

- [Preview XAML beside its source](#preview-xaml-beside-its-source)
- [Preview different data states](#preview-different-data-states)
- [Check several cultures side by side](#check-several-cultures-side-by-side)
- [Move a control on the canvas](#move-a-control-on-the-canvas)
- [Catch visual regressions](#catch-visual-regressions)
- [Check XAML beyond the open tab](#check-xaml-beyond-the-open-tab)
- [Pick a running element](#pick-a-running-element)
- [Locate a broken binding](#locate-a-broken-binding)
- [Try a temporary property value](#try-a-temporary-property-value)
- [Update a running view](#update-a-running-view)

## Preview XAML beside its source

[Watch the clip](clips/split.mp4) · 38 seconds · Walkthrough · Available in 0.1.19

Build the project once, so its types are known, then open its XAML. If a vendor control cannot load, read the missing assembly name in Diagnostics and refresh after rebuilding the library.

1. Build the project once, then press Shift+F7 to split the document.
2. Compare the view with its markup: the heading, the count and the two buttons.
3. Edit the markup, and the view follows: rename the heading Orders to ship.
4. Choose Turn the split to stack them. Open designer adds the outline and inspector.

Adjust the split direction and zoom without leaving the document. Only one split owns the active preview at a time.

If the preview reports missing dependencies, confirm that the file belongs to a loaded project and the project can build. See [assembly and resource lookup](../xaml-preview-dependencies.md).

## Preview different data states

[Watch the clip](clips/scenarios.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Use CounterApp to compare Initial and Counted. For an error-state preview like the one shown, choose a scenario supplied by that project. Build factories before running them.

1. Open XAML Designer and choose a source preview.
2. Select a scenario and refresh. Check the text in the view.
3. Switch to a compiled preview to check the built view.

CounterApp includes Initial, Counted and Large count. In Preview settings clear App resources for this sample, select the scenario and refresh. The view loads Themes/Colors.xaml directly.

A compiled view can execute constructors and code-behind. Only preview projects you trust. For constructor dependencies see [scenario factories and design data](../xaml-preview-scenarios.md).

## Check several cultures side by side

[Watch the clip](clips/variants.mp4) · 31 seconds · Walkthrough · Requires a newer build than 0.1.19

Compare text lengths and alignment before a release. A culture changes resources only when matching translations exist. Identical labels can be correct for literal text.

1. Open Preview variants. Choose Culture across the grid.
2. Select cultures, check the tile count and choose Render.
3. Compare the tiles. Open one at 100% to check for clipping.

Use size across and culture down to test one layout under several constraints. A maximum of 12 tiles renders sequentially. Check right-to-left flow and whether the view forces its own language.

A failed tile displays its own error. Edit the view, then choose Render again. Cancel finishes the current tile first. Export the grid as individual PNGs for a design review.

## Move a control on the canvas

[Watch the clip](clips/layout.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Work on a supported child and inspect the proposed layout changes. Margins and alignment can both affect position. Cancel if the edit moves a sibling unexpectedly.

1. Select the element and inspect its Layout details.
2. Choose Edit layout and adjust the selected bounds.
3. Compare the XAML on both sides before applying.

Check the selected parent, available space and actual bounds before moving the child. Compare the proposed margin and alignment changes. Keep the source version that also works at a second window size.

Unsupported layouts can limit direct manipulation. Check [canvas interactions and layout editing](../xaml-preview-interaction.md) before replacing a bound value manually.

## Catch visual regressions

[Watch the clip](clips/snapshots.mp4) · 27 seconds · Setup tour · Available in 0.1.19

Use a stable scenario, artboard size and theme. Approve a known-good render first. Keep the baseline unchanged while investigating an unexpected difference.

1. Open the view and choose the scenario to preserve.
2. Use Approve snapshot in the designer controls.
3. Run Compare all view snapshots after editing the view.

Compare with snapshot reuses the original artboard settings. Choose Compare all to distinguish changed, new, missing and failed views. A failed render cannot establish whether pixels match.

The default Snapshots folder contains PNGs and snapshots.json. Review the files before sharing. Keep themes and animation state consistent and approve only intentional changes.

## Check XAML beyond the open tab

[Watch the clip](clips/accessibility.mp4) · 26 seconds · Walkthrough · Available in 0.1.19

Run a project check after editing shared names or bindings. Treat the accessibility report as a starting point. Test keyboard navigation and screen reader output in the running application too.

1. In Problems, choose Check XAML and inspect the project column.
2. Run Accessibility report and read the finding counts.
3. Use Copy as Markdown to share the report with a reviewer.

Check icon-only controls for a meaningful automation name. Review labels and keyboard access. Open an issue to navigate to the owning project, especially for linked files.

Open buffers take precedence over disk. Build diagnostics remain separate. Rerun Check XAML after editing a shared resource or after fixing malformed markup.

## Pick a running element

[Watch the clip](clips/live.mp4) · 30 seconds · Walkthrough · Available in 0.1.19

Start a trusted WPF project with inspection. Use the picker when several controls share the same text. Confirm the selected instance in the tree before tracing a binding.

1. Start Run with XAML inspection and open Live XAML.
2. Choose Pick from app. Select the control in the running window.
3. Read its binding source and open the matching declaration.

Use **Run with XAML inspection** for normal use or **Debug with XAML inspection** when breakpoints matter. Follow the window and parent chain in the tree to distinguish repeated item containers.

A generated template instance may have no single editable declaration. Check the binding source and template owner. See [binding navigation](../xaml-binding-navigation.md).

## Locate a broken binding

[Watch the clip](clips/bindings.mp4) · 65 seconds · Walkthrough · Available in 0.1.19

A path that matches nothing fails quietly in the running app. WpfStudio checks each binding path against its source while you edit, and the designer's preview shows where a path stops.

1. Misspell Count as Cuont in the count's Text binding. A warning underlines it.
2. Point at it: Cuont isn't a property of CounterViewModel. Did you mean Count?
3. Problems lists it with its file and line. Double-click it to go there.
4. Open View › XAML Designer. The preview has no count, and Diagnostics says why.
5. Choose Explain binding. The steps show where the path stops: Cuont.
6. Choose Show binding XAML to select it in the editor, and correct it to Count.
7. The warning clears, and the preview shows the count again.

A null intermediate object and a missing property need different fixes: the steps say which one stopped the path. In a running app, **Binding issues** groups the failures WPF reported; expand one and choose an instance to inspect its source object. See [binding diagnostics](../xaml-binding-diagnostics.md).

## Try a temporary property value

[Watch the clip](clips/appearance.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Use a temporary override to isolate a style problem. Keep the original binding in mind. Applying a literal to source can replace that binding.

1. Check Appearance to see which value wins.
2. In Live XAML, validate a temporary value and try it.
3. Reset the override or review the source diff before applying.

Inspect the winning style, local value or inheritance source. **Validate** checks a proposed value. **Try value** can temporarily replace a binding without writing through its source. Null and empty text are distinct.

**Reset override** restores the previous value when possible. It cannot undo application callbacks. If the result is uncertain, use Check edit outcome before retrying. See [appearance inspection](../xaml-appearance.md).

## Update a running view

[Watch the clip](clips/xaml-hot-reload.mp4) · 27 seconds · Setup tour · Available in 0.1.19

Build and launch with inspection before editing. Change the heading text or margin first. For reproducible design data, review the selected element’s DataContext before saving any captured values.

1. Start with XAML inspection. Keep XAML Hot Reload enabled.
2. Edit a supported property and pause or save the file.
3. Verify the running instance. Rebuild if source verification fails.

Keep **Verify source on build** enabled. Changes such as text, margin and brush values apply as temporary overrides to matching elements. Disconnecting restores the original values. Use C# Hot Reload separately for method edits.

For a reproducible preview choose **Capture as preview data** on a live element. Deselect sensitive or irrelevant values, verify the design data and project edits, then open the designer. Check truncated lists and nested properties.
