# Debugging and diagnostics

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#debug)

[Watch the full demo](walkthroughs/debugging.mp4) · 4 minutes · All 6 topics in one narrated video

**In this chapter**

- [Stop at a line of code](#stop-at-a-line-of-code)
- [Read inline values at a stop](#read-inline-values-at-a-stop)
- [Trace a blocked UI thread](#trace-a-blocked-ui-thread)
- [Inspect a JSON string](#inspect-a-json-string)
- [Group recurring log messages](#group-recurring-log-messages)
- [Run C# with Hot Reload](#run-c-with-hot-reload)

## Stop at a line of code

[Watch the clip](clips/debug.mp4) · 29 seconds · Setup tour · Available in 0.1.19

Use the runnable CounterApp from the Start page. Set a breakpoint on Count++ inside Increment, start debugging and click Increment in the running app. The Order Desk exercise is a test project.

1. Place the caret on Count++ and press F9.
2. Press F5 and click Increment in the running app.
3. Inspect the breakpoint list. Shift+F5 stops debugging.

Use the bundled executable CounterApp for this exercise. F5 starts debugging. Ctrl+F5 runs without the debugger. F10 steps over, F11 steps into and Ctrl+F10 runs to the cursor. Other breakpoints can interrupt a run to cursor.

Choose Install debugger if prompted. Check the startup project, framework and Debug configuration for unbound breakpoints. Install the appropriate developer pack for a legacy WPF project.

## Read inline values at a stop

[Watch the clip](clips/inline.mp4) · 30 seconds · Setup tour · Requires a newer build than 0.1.19

While paused in Label, compare its arguments with the caller. Watch for changes when you step within the same method. The clip shows where to enable the option.

1. Set a breakpoint on a line that reads a local variable.
2. Search for inline values. Hide means the feature is already on.
3. When paused, read the values from the signature to the stopped line.

Step within the same method and watch for highlighted changes. A local that shadows a member can leave the member labeled with this. Only lines through the current stop participate.

If no values appear, confirm that execution is paused in the open C# method. Check Locals for values unavailable at this point and use the palette to show inline values again.

## Trace a blocked UI thread

[Watch the clip](clips/threads.mp4) · 63 seconds · Walkthrough · Requires a newer build than 0.1.19

Task.Wait on the UI thread is a clue. Check what needs that thread to continue before concluding that there is a deadlock. In this clip the debugger is attached to a practice app whose UI thread waits for a task, while that task waits for the UI thread.

1. With the debugger attached to the frozen app, choose Debug › Pause.
2. Choose Debug › Threads and stacks. The summary says what stands out.
3. Select the UI thread: its stack shows the wait, under it your code.
4. Select the thread that waits for the UI thread: the other half.
5. Choose Stacks to merge the threads by the frames they share.
6. Back on Threads, double-click your frame to open its line in the editor.

Filter by name and inspect the first application frame above a runtime wait. Up to 200 threads and 100 frames per thread are read. A possible deadlock warning is evidence to investigate; it does not identify a lock owner. Resume and pause again for a new sample. Stale stacks clear while the application runs.

## Inspect a JSON string

[Watch the clip](clips/visualiser.mp4) · 29 seconds · Sample debugger data · Available in 0.1.19

The debugger viewer here uses a sample reply containing an order and a line item. Check the formatted value against the debugger text if escaping looks unexpected.

1. While paused, click View beside a string in Locals or Watches.
2. Choose JSON to inspect nested properties and arrays.
3. Find a value or copy the text before resuming execution.

Switch between Text, JSON, XML and As the debugger shows it. Use Ctrl+F for long strings. For collections, inspect rows and load the next 100 items. A dictionary has Key and Value columns.

Lazy LINQ results may have no table because inspecting them would require enumeration. The viewer closes when execution continues. Copy only non-sensitive content before resuming.

## Group recurring log messages

[Watch the clip](clips/logs.mp4) · 26 seconds · Walkthrough · Requires a newer build than 0.1.19

Open the example orders.txt under Debug › App logs › Browse. Two customer lookups time out among six entries. The clip shows the same entries in a .log file.

1. Open App logs and choose the log file. Check the levels.
2. Search for lookup to leave just two matching warnings.
3. Switch to Top messages to see the count for that message.

Choose a detected log or use Browse for the included orders.txt file. Search for `lookup`, then clear the filter and select **Top messages**. Expect two occurrences of Customer lookup timed out.

Check the time range, level chips, selected file and category if a known message disappears. Enable Follow for a growing file and click a source-bearing stack frame to navigate.

## Run C# with Hot Reload

[Watch the clip](clips/hot-reload.mp4) · 27 seconds · Setup tour · Available in 0.1.19

Choose a runnable project. Change the body of a method and save. Try an edit that does not change a type’s shape first so that you can check state survives.

1. Use Alt+F10 for Run with Hot Reload.
2. Edit a method body and save it with Ctrl+S.
3. Check the toolbar status before testing the changed method.

The IDE starts dotnet watch using the chosen launch settings. Saved method-body edits can apply in place. A type-shape change can trigger a restart and lose in-memory state.

Read Output for watcher messages and Problems for compilation failures. Stop the watcher before starting a separate run. Use XAML inspection for live markup changes.
