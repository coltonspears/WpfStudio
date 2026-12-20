# More editor tools

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#hierarchy)

[Watch the full demo](walkthroughs/code-tools.mp4) · 6 minutes · All 10 topics in one narrated video

**In this chapter**

- [Trace a type hierarchy](#trace-a-type-hierarchy)
- [Read a .NET implementation](#read-a-net-implementation)
- [Keep the enclosing method in sight](#keep-the-enclosing-method-in-sight)
- [Insert a reusable snippet](#insert-a-reusable-snippet)
- [Try local code suggestions](#try-local-code-suggestions)
- [Control what changes on save](#control-what-changes-on-save)
- [Fix or suppress a diagnostic](#fix-or-suppress-a-diagnostic)
- [Move a type to its own file](#move-a-type-to-its-own-file)
- [Convert a WPF property](#convert-a-wpf-property)
- [Connect a XAML event handler](#connect-a-xaml-event-handler)

## Trace a type hierarchy

[Watch the clip](clips/hierarchy.mp4) · 26 seconds · Walkthrough · Available in 0.1.19

Find the implementations of an abstract Report without searching for the text of the class name. Expand the derived rows in Search before opening an implementation.

1. Place the caret on the declaration of Report.
2. Choose Type hierarchy or press Ctrl+Alt+F12.
3. Check the base and derived type counts in Search.

In Reports.cs, Report has object above it and Invoice below. Expand the row in Search and open Invoice. On a member, inspect the containing type and use **Alt+Home** to navigate to its base.

Check which projects are loaded before interpreting a short list. An implementation in another repository cannot appear among the solution’s derived types.

## Read a .NET implementation

[Watch the clip](clips/external.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Follow DateTime.Today.ToString() into the runtime. The read-only C# is reconstructed from the assembly. Use it to inspect control flow, then navigate back to edit your caller.

1. Place the caret on the framework method ToString.
2. Press F12. Check the decompiled DateTime tab.
3. Read the overloads and use **Ctrl+Minus** to return.

Ctrl+click and Ctrl+F12 also work for supported external symbols. Alt+F12 peeks. Follow types and members from a decompiled tab to other definitions. Local names, comments and formatting may differ from the original.

The first lookup can take a few seconds. If only a signature appears, check the note about the implementation assembly. If creation fails, inspect Output and confirm the generated-source cache is writable.

## Keep the enclosing method in sight

[Watch the clip](clips/sticky.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Open a file of at least 50 lines and scroll through a long method. Check the declaration pinned above the visible lines before editing a similarly named block.

1. Open the long C# file and scroll into Refresh.
2. Use the pinned opening lines to identify the enclosing method.
3. Search for Sticky scroll to toggle the pinned lines.

The bar keeps the innermost scopes visible, including regions and nested XAML. Click a pinned declaration to return to it. The default maximum is five lines. Choose one to ten under **Settings › Text editor**.

For a short practice file, try a longer one or insert enough sample lines to exceed the threshold. The bar follows the first visible line, while the navigation breadcrumb follows the caret.

## Insert a reusable snippet

[Watch the clip](clips/snippets.mp4) · 25 seconds · Walkthrough · Available in 0.1.19

Add a snippet to the project’s .wpfstudio/snippets folder and run Reload snippets. Use a distinctive shortcut so you can find it among the built-ins.

1. Choose Insert snippet with a code editor active.
2. Search the palette for a template such as property.
3. Choose an entry. Tab through its placeholders after insertion.

Share Visual Studio `.snippet` files or compatible JSON in `.wpfstudio/snippets`. To keep one personal, run **Open your snippets folder**. Choose **Surround with** using Alt+Shift+S to wrap selected code.

After changing a file outside the IDE, run **Reload snippets** and check the language and shortcut. See the [snippet format and examples](../snippets.md).

## Try local code suggestions

[Watch the clip](clips/assist.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Enable the experimental options separately so you can tell a reordered completion list from an inline suggestion. Read the proposed text before accepting it.

1. Open Settings › Experimental and enable Code Assist.
2. Choose a local model and enable line suggestions if desired.
3. Review the grey continuation in C#. Tab accepts it.

With reordering enabled, look for a star next to suggestions after a dot. Accept a selected completion with Tab or Enter. Inline continuations are separate and use Tab at the end of a line.

Silence on many lines is expected. Check both switches and the selected model before treating missing suggestions as a loading failure. See [Code Assist](../code-assist.md).

## Control what changes on save

[Watch the clip](clips/format.mp4) · 30 seconds · Setup tour · Available in 0.1.19

Start with a small scope. Compare with the saved file before running cleanup over a project, especially when the team uses a shared .editorconfig.

1. Check the encoding, line endings and indentation in the status bar.
2. Review Files and saving, including automatic saves.
3. Run Code cleanup on one document before widening the scope.

Use **Format only the lines I changed** to keep unrelated lines intact. **Ctrl+K, Ctrl+E** runs the configured cleanup steps in the active editor. Choose line-ending and encoding actions separately in the status bar.

Project-wide cleanup saves edits to closed files immediately. Workspace undo cannot restore those writes. If another program changes the file, compare versions before choosing whether to reload.

## Fix or suppress a diagnostic

[Watch the clip](clips/diagnostics.mp4) · 30 seconds · Walkthrough · Available in 0.1.19

Open Problems after editing a public member. Distinguish a compiler error from a warning before deciding whether to change a rule. Prefer a narrow fix for an isolated problem.

1. Select a diagnostic and read its code and project.
2. Open its location. Press **Ctrl+Period** to inspect fixes and Fix all scopes.
3. If intentional, check suppression choices for the selected warning.

A repeatable **Ctrl+Period** fix may offer document, project and solution scopes. Check the number of affected files. If a large fix times out, retry in a smaller scope.

Compiler errors cannot be suppressed. Use a local pragma for a compiler warning or a suppression file for a supported analyzer. After setting severity in .editorconfig, reload the workspace to refresh Problems.

## Move a type to its own file

[Watch the clip](clips/files.mp4) · 27 seconds · Setup tour · Requires a newer build than 0.1.19

In a file declaring Report and Invoice, place the caret on Invoice. Check filenames and namespace updates in the review. A collision or ambiguous move can leave a file out.

1. Identify the type that should move out of Reports.cs.
2. Run Move type to its own file for an eligible declaration.
3. Check both declarations and their imports when reviewing the move.

Move type creates a new file for a selected declaration. Rename file to match type changes the filename when there is one type. Sync namespaces with folders also checks imports, qualified references and XAML class names.

Review skipped files and collisions before applying. Linked files and files with multiple namespaces may need manual decisions. Rebuild to check custom resource lookups that depend on paths.

## Convert a WPF property

[Watch the clip](clips/wpf-refactor.mp4) · 28 seconds · Setup tour · Requires a newer build than 0.1.19

Use an ordinary get/set auto-property on a class derived from DependencyObject. Check whether callers depend on a restricted setter before selecting the conversion.

1. Find a DependencyObject subclass such as OrderTile.
2. Place the caret on Label and press **Ctrl+Period**.
3. Choose a dependency property conversion and inspect the wrapper.

The conversion registers a field such as LabelProperty and replaces the auto-property with a wrapper. Choose the callback option when the control must react to changes. A restricted setter can produce a read-only registration.

A nonconstant initializer can share a mutable value between instances, so conversion may be unavailable. For view models, look for the separate notifying property action on INotifyPropertyChanged classes.

## Connect a XAML event handler

[Watch the clip](clips/events.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Use the root x:Class and a compatible instance method. If the name is missing, generate a handler and inspect the code-behind before saving both buffers.

1. Check the Click value and handler name in XAML.
2. Open the diagnostic. Press **Ctrl+Period** to create the missing method.
3. Verify the generated signature in the code-behind.

Try `Click="CreateClick"` on a Button in a view that has a matching code-behind class. Completion offers compatible methods. F12 opens the selected handler. A generated handler edits the buffers, so save both files.

If generation is missing, check the root x:Class, the event signature, duplicate method names and whether the target is generated or read-only. Reopen the action after typing changes.
