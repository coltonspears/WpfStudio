# Editing and C# analysis

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#carets)

[Watch the full demo](walkthroughs/editor.mp4) · 5 minutes · All 9 topics in one narrated video

**In this chapter**

- [Edit several occurrences](#edit-several-occurrences)
- [Paste as code](#paste-as-code)
- [Change a method signature](#change-a-method-signature)
- [Generate a constructor](#generate-a-constructor)
- [Search for a code pattern](#search-for-a-code-pattern)
- [Investigate unused code](#investigate-unused-code)
- [Measure code complexity](#measure-code-complexity)
- [Test a regular expression](#test-a-regular-expression)
- [Try a C# scratchpad](#try-a-c-scratchpad)

## Edit several occurrences

[Watch the clip](clips/carets.mp4) · 30 seconds · Walkthrough · Requires a newer build than 0.1.19

Select a local name in a small method. Check each highlighted occurrence before typing. For a symbol used across files, use Rename instead.

1. Select name in the parameter list.
2. Press **Shift+Alt+Semicolon** to select every match in the file.
3. Check all three selections. Type once and press Esc when done.

Ctrl+Alt+click toggles individual carets. With no selection, **Shift+Alt+Period** adds the next occurrence of the same whole word. With text selected, matching can also include parts of words.

**Shift+Alt+Comma** removes the most recently added caret. Select-all stops at 10,000 occurrences. If a selection spans unrelated scopes, cancel and use a symbol-aware edit.

## Paste as code

[Watch the clip](clips/clipboard.mp4) · 24 seconds · Setup tour · Requires a newer build than 0.1.19

Try copying a short JSON object such as `{"id":104}`. Decide whether you need an escaped string, a C# type, or an earlier clipboard entry.

1. Put the caret where the converted text should go.
2. Search for Paste as and choose the target syntax.
3. For a previous copy, use Paste from history in the editor.

Use **Ctrl+Shift+V** in a code editor to search the last 30 editor copies and cuts. Check the full preview because two versions can start with the same line. Copies over one million characters are excluded from history.

Try Paste as XML-escaped text for literal ampersands in XAML. Use Paste JSON as C# classes for a data model. If an option is unavailable, check both file type and clipboard content.

## Change a method signature

[Watch the clip](clips/signature.mp4) · 29 seconds · Walkthrough · Available in 0.1.19

Swap two parameters without manually rewriting the callers. Check named arguments and any calls outside the loaded projects before saving.

1. Place the caret on Label. Press Ctrl+F6.
2. Select name and move it below number.
3. Check the new order. Review changes to inspect every caller.

After moving `number` above `name`, look for the new signature `Label(int number, string? name)` and check that the call passes the number first. Review additions individually, especially a new required argument.

A public API can have callers outside this workspace. Build and run tests after saving. If the signature or callers changed during the review, start again from the new declaration.

## Generate a constructor

[Watch the clip](clips/members.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Initialize region and limit together. Select just the fields the caller must supply and check the generated assignments before applying.

1. Place the caret on the containing type, OrderDesk.
2. Choose Generate constructor from the palette.
3. Select both fields and review the generated constructor.

In the supplied project, change the inline defaults to constructor parameters only if you also update callers. Generating a parameterized constructor can remove the implicit parameterless constructor. Search for `new OrderDesk()` before committing.

The same command family includes generating equality members and overrides, extracting an interface and pulling members up. Check the selected members and target type in each review.

## Search for a code pattern

[Watch the clip](clips/structural.mp4) · 30 seconds · Walkthrough · Requires a newer build than 0.1.19

Find null comparisons even when spacing differs. A type can overload ==, so inspect the operator before changing comparisons to pattern matching.

1. Find a representative comparison such as name == null.
2. Pick the null comparison example. $x$ stands for the expression.
3. Choose Find. Review each match before Replace selected.

Use `$x$ == null` as the pattern and `$x$ is null` as the replacement. Narrow the placeholder to a type or a regular expression if too many expressions qualify. The reverse spelling `null == x` needs a second search.

After editing a matched file, run Find again before replacing selected results. Replace all searches changed files again. Inactive #if branches stay outside the search.

## Investigate unused code

[Watch the clip](clips/unused.mp4) · 29 seconds · Walkthrough · Requires a newer build than 0.1.19

Check whether a retired export method can go. Search for configuration strings, reflection and external consumers before deleting a public member.

1. Open Find unused code. Choose the scope and exclusions.
2. Choose Find and expand the project to inspect candidates.
3. Inspect the result tree. Check the evidence before Remove or Ignore.

The practice project includes `RetiredExport` as a deliberate candidate. Expand the containing class. If a text filter hides the row, clear it and inspect the tree and the member-kind filters.

**Probably unused** indicates uncertainty. Look for dynamically loaded names, conditional code and XAML references. Ignore an intentional extension point or review Remove before making changes.

## Measure code complexity

[Watch the clip](clips/metrics.mp4) · 26 seconds · Walkthrough · Available in 0.1.19

Start with one file before measuring a large solution. Use a high score to decide which methods and tests deserve closer inspection.

1. Open Code metrics, select the scope and click Calculate.
2. Expand the tree to compare methods and complexity.
3. Filter by Label. Press Enter on a result to open its declaration.

The attention defaults are complexity of at least 15 or maintainability below 20. Toggle **Only show what needs attention** to concentrate the list. Adjust the two limits per solution and export CSV for review.

**Hotspots** multiplies complexity by commits to the member’s file. Compare the same time range. A file rename starts new history and file activity can come from other methods in the file.

## Test a regular expression

[Watch the clip](clips/regex.mp4) · 36 seconds · Walkthrough · Available in 0.1.19

Match ORD-104 and ORD-225 but leave REF-404 alone. Try `ORD-(?<id>\d+)` with replacement `invoice-${id}`. Use a short timeout while refining a pattern.

1. Open Regular expression workbench from the palette.
2. Enter the pattern and sample. Check both highlighted order IDs.
3. Choose Replace. Reuse the id group and verify the refund is unchanged.

Use **Matches** to inspect the captured id, **Explain** to examine the pattern, **Split** to check boundaries and **C# code** to get correctly escaped source. The tool evaluates the .NET pattern as you edit.

Timeouts of 0.5, 2 and 10 seconds are available. Reduce the input before lengthening a timeout. The viewer lists up to 1,000 matches and refuses samples over 1 MB.

## Try a C# scratchpad

[Watch the clip](clips/scratchpad.mp4) · 28 seconds · Walkthrough · Requires a newer build than 0.1.19

Use a scratchpad to reproduce a calculation outside the solution. Try `Console.WriteLine(3 * 14);` and look for 42 in Output.

1. Choose New C# scratchpad under Tools.
2. Edit the starter program. Ctrl+Alt+F5 saves and runs it.
3. Read the exit code and the program output in Output.

The .NET 10 SDK or later runs the saved file. Output lists build time, run time and exit code. A compile error takes you to its line. **Stop scratchpad** stops the program and its child processes.

If a project type cannot be resolved, use **Reference the current project** and check the generated `#:project` line. Use **Add package** for an external library.
