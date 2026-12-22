# Authoring XAML

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#toolbox)

[Watch the full demo](walkthroughs/xaml.mp4) · 10 minutes · All 14 topics in one narrated video

**In this chapter**

- [Insert a control](#insert-a-control)
- [Expand a XAML abbreviation](#expand-a-xaml-abbreviation)
- [Set padding on a button](#set-padding-on-a-button)
- [Build a binding](#build-a-binding)
- [Bind to another element](#bind-to-another-element)
- [Insert a grid row](#insert-a-grid-row)
- [Extract a UserControl](#extract-a-usercontrol)
- [Customize a control template](#customize-a-control-template)
- [Trace a colour to its source](#trace-a-colour-to-its-source)
- [Turn SVG into a WPF resource](#turn-svg-into-a-wpf-resource)
- [Move visible text into resources](#move-visible-text-into-resources)
- [Find repeated values and unused resources](#find-repeated-values-and-unused-resources)
- [Rename a named element](#rename-a-named-element)
- [Audit the app’s keyboard shortcuts](#audit-the-apps-keyboard-shortcuts)

## Insert a control

[Watch the clip](clips/toolbox.mp4) · 49 seconds · Walkthrough · Available in 0.1.19

Add a button to the StackPanel that holds Add order and Review. Put the caret at the end of the last element's line inside the panel, so the new element gets the panel's indent.

1. Put the caret after the Review button, and choose WPF › Insert control.
2. Type button. The right side shows the XAML it will insert.
3. The command is CounterViewModel's IncrementCommand, not a placeholder.
4. Press Enter. Its text is selected: type Add another, then press Tab.
5. Press Enter to finish. Shift+F7 shows the new button beside the others.

The list includes project controls and common layouts. When the view's data type is known, the inserted markup binds to its properties; when it is not, check each placeholder. Enter finishes the snippet.

If a custom control is missing, build its project and refresh the WPF index. For a new file, use **New WPF item** with Ctrl+Shift+N.

## Expand a XAML abbreviation

[Watch the clip](clips/abbreviations.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Try `sp>btn{Save}+btn{Cancel}` in an empty container. The greater-than sign nests controls and plus adds a sibling. Undo once if the expanded layout is wrong.

1. Type the abbreviation between tags and select it.
2. Press Alt+Shift+E to expand the StackPanel.
3. Check both buttons. Edit the labels and format the file.

Try `Grid[rows=Auto,* cols=*,200]>sp@r1>btn{Save}+btn{Cancel}`. You should get two row definitions, two columns and a StackPanel in the second row. Use Alt+Shift+W to wrap an existing element.

A malformed abbreviation leaves the original text in place and reports a character position. XAML analysis still needs to validate the generated property and type names.

## Set padding on a button

[Watch the clip](clips/properties.mp4) · 29 seconds · Walkthrough · Available in 0.1.19

Put the caret on Add order. In the grid, 16,6 means 16 on each horizontal side and 6 on each vertical side. Check the markup after experimenting.

1. Put the caret inside the Button start tag and press F4.
2. Look at the properties the element already sets.
3. Filter by Padding. Edit the sides and check the source.

Use **Each side** to separate the four values. For a symmetric button, set left and right to 16, top and bottom to 6. Reset removes a local setting so that inherited or styled values can win.

The grid edits the file as you go. Use Ctrl+Z in the editor to undo a change. For a temporary runtime experiment use Live XAML instead.

## Build a binding

[Watch the clip](clips/binding.mp4) · 90 seconds · Walkthrough · Requires a newer build than 0.1.19

Start with `Text="{Binding Count}"` in the practice project's MainWindow.xaml. The form reads the source type from the declared data context, so a wrong data context shows up as the wrong type or as missing suggestions.

1. Put the caret in the count's Text binding, and choose WPF › Edit binding.
2. The form reads the binding as written: its source, its path and the path's type.
3. Open Source to see where a value can come from. Keep Data context.
4. Open Path: the suggestions are CounterViewModel's properties, each with its type.
5. Mode and Update source start at the property's defaults. Keep them for a count.
6. Type Orders: {0} as String format. The line below formats a sample number.
7. Check Preview: it is the attribute exactly as Apply writes it. Choose Apply.
8. The binding is written as one change; Ctrl+Z undoes it. Shift+F7 shows the result.

Use Element by name for a named peer, Relative source for the element itself or an ancestor, and Resource for a keyed source. Check Mode and Update source separately when edits do not flow back.

For a read-only count, the generated markup holds Path=Count or the equivalent short path. For a missing suggestion, inspect the declared data context and the owning project.

## Bind to another element

[Watch the clip](clips/bindsource.mp4) · 67 seconds · Walkthrough · Requires a newer build than 0.1.19

Bind the heading's text to the window's title. The source decides which properties Path suggests, so choose the source first.

1. Put the caret in the heading's Text, Open orders, and choose WPF › Edit binding.
2. Choose Relative source. An ancestor of type… is ready, with the window.
3. Open Ancestor type: the elements above the heading, nearest first. Keep Window.
4. Open Path: now the suggestions are Window's properties. Type Title.
5. Check Preview, and choose Apply.
6. Press Shift+F7: the heading now shows the window's title, Order desk.

On a plain value, the form starts a new binding and says which value Apply replaces. Choose **This element (Self)** to bind to another property of the same element, or Element by name for a named peer. Level picks a farther ancestor of the same type.

## Insert a grid row

[Watch the clip](clips/grid.mp4) · 29 seconds · Walkthrough · Requires a newer build than 0.1.19

Make space above the order count. Grid indices start at zero. Watch the child list to see why a button moved after an insertion.

1. Put the caret on the child in row 1. Choose Edit grid rows and columns.
2. Select row 1 and click Insert above.
3. Read What moves. Apply once, or cancel to leave the file intact.

The count should move from row 1 to row 2 and the actions from 2 to 3. Spans crossing the insertion can grow. Review both the definition changes and the list of affected children.

Deleting an occupied row can also delete controls. Read the relocation choice before confirming. Ctrl+Z undoes an applied operation. If the source changed, reopen the form from fresh markup.

## Extract a UserControl

[Watch the clip](clips/extract.mp4) · 30 seconds · Walkthrough · Requires a newer build than 0.1.19

Move the action buttons into OrderActions. Check any references to names outside the selected panel before accepting a new namescope.

1. Place the caret on the StackPanel that contains both buttons.
2. Run Extract to UserControl and choose a destination folder.
3. Name it OrderActions. Review the two new files and the original view.

The replacement should keep placement attributes such as Grid.Row. Check that the new control inherits the expected DataContext and that any copied view resources resolve. Save the new XAML and code-behind tabs.

A root element, an event handler inside the selection or a named child used from code can block extraction. Check ElementName, x:Reference and ancestor lookups manually across the new control boundary.

## Customize a control template

[Watch the clip](clips/template.mp4) · 30 seconds · Walkthrough · Available in 0.1.19

Give one button a custom appearance. Use an explicit key to restrict the change to controls that reference it. Check disabled, pressed and focused states afterward.

1. Select the Button tag and run Edit a copy of the template.
2. Pick the source theme and destination dictionary.
3. Use OrderButton as the key. Review the resource and its use.

Use the element’s resources for one instance, the view’s resources for several siblings or an application dictionary for broader reuse. Check whether the destination dictionary is actually merged.

A template changes the control tree. A style can instead set properties without replacing that tree. For an isolated test, avoid making the new style implicit for the entire type.

## Trace a colour to its source

[Watch the clip](clips/colour.mp4) · 27 seconds · Setup tour · Available in 0.1.19

Find a foreground colour in XAML. Try a different hue on a literal. If the swatch takes you to a resource, check the other uses before changing it.

1. Locate the Foreground value on the heading.
2. Run Pick colour with the caret in the literal.
3. Enter accepts the new colour. Esc keeps the original hex value.

Click a literal swatch to adjust hue, brightness, saturation and opacity. Look for **Use resource** when an existing brush matches. Clicking a resource swatch goes to the definition.

Swatches appear after a pause on visible lines in supported colour properties. Files over 1 MB are excluded. Hover path data to inspect a drawing and its dimensions.

## Turn SVG into a WPF resource

[Watch the clip](clips/svg.mp4) · 31 seconds · Walkthrough · Requires a newer build than 0.1.19

Try a small check mark with one filled path. Pick a descriptive resource key. Check thin edges against both background colours before inserting it.

1. Choose Import SVG as XAML. Supply the SVG source.
2. Choose DrawingImage resource and set the key to DoneIcon.
3. Compare the small and large previews before copying the result.

Try `<svg viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg"><path fill="#3478e0" d="M2 12 L5 9 L10 14 L19 4 L22 7 L10 20 Z"/></svg>`. Inspect the generated path before saving a resource dictionary.

If the result differs, check conversion warnings and simplify unsupported effects in the source. Increase precision for very small coordinates. Test the drawing on light and dark surfaces.

## Move visible text into resources

[Watch the clip](clips/localise.mp4) · 28 seconds · Walkthrough · Requires a newer build than 0.1.19

Select a .resx with a public strongly typed class first. The practice project has no resource file, so it shows the warning that explains why Move is disabled.

1. Run Find XAML text to move to resources and choose the scope.
2. Filter by Review. Check the suggested key and the target file.
3. Resolve any target warning. Review the changes before moving text.

Check labels, tooltips, content and automation names. Keep identical text under one key only when it has the same meaning in every context. Inspect the proposed x:Static references before accepting.

The scan does not translate text or create a missing .resx. Use the resource table for language columns and the public class. Rerun the scan after editing the files.

## Find repeated values and unused resources

[Watch the clip](clips/cleanup-xaml.mp4) · 29 seconds · Walkthrough · Available in 0.1.19

Check a repeated padding such as 16,6. Lower the minimum occurrence count if you expect two matches. Look for dynamic resource use before removing anything.

1. Run Find repeated XAML values from the palette.
2. In Cleanup, choose a scope and set the minimum count.
3. Select Find. Inspect the occurrences before extracting a resource.

The default minimum is four occurrences. A matching existing resource can surface with two. Equivalent spellings such as White and #FFF are grouped. Open each use and untick exceptions.

Check resource reachability and whether runtime theme changes need DynamicResource. Cleanup also surfaces potentially unused resources. Rescan after changing the file.

## Rename a named element

[Watch the clip](clips/names.mp4) · 33 seconds · Walkthrough · Available in 0.1.19

When changing a field name, look for the declaration, its ElementName bindings and the code-behind. Rebuild before testing the compiled application.

1. Find the x:Name declaration and check its namescope.
2. Press Shift+F12. Inspect both XAML and C# uses.
3. Press F2 and review the proposed edits in both files.

Check that both files refer to the same named element. A template has its own namescope and can contain a different element with the same spelling. Inspect each selected reference before applying.

Editor field information follows unsaved XAML. A running application still uses its build. See [named-element resolution](../xaml-named-elements.md).

## Audit the app’s keyboard shortcuts

[Watch the clip](clips/app-keys.mp4) · 29 seconds · Walkthrough · Requires a newer build than 0.1.19

Use this report for the application you are building. To reassign an IDE command, use Keyboard shortcuts in Settings. Check the selected window before copying a free gesture.

1. Run Keyboard map of this app in a WPF workspace.
2. Find Ctrl+N and its command in MainWindow.xaml.
3. Add Alt and compare the available keys in the selected scope.

Check the command, source line and active window for each gesture. Find duplicate access keys, keys a text box handles first, and menu labels that advertise an unbound shortcut. Click a free key to copy a KeyBinding.

The map reads source. A binding-created gesture can appear as set in code. Test the resulting key with focus on text input, a list and the main window.
