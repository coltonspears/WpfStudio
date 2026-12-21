using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AvalonDock;
using AvalonDock.Layout;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Debugging;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.App.Tests;

/// <summary>The user guide's walkthrough of stepping through code in a running app; see ShellSmokeTests.GuideScenes.cs for the shared helpers.</summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> DebuggingGuideScenes() => new()
    {
        ["stepping"] = RecordSteppingAsync,
    };

    /// <summary>
    /// The practice app's invoices. The comment over VolumeDiscount says what it should do; the code asks for more than 500,
    /// so an order of exactly 500 gets no discount, which is what the scene finds.
    /// </summary>
    private const string GuideDeskInvoices = """
        namespace OrderDesk;

        /// <summary>Invoices: an order's lines, its volume discount and the tax of the customer's region.</summary>
        public static class Invoices
        {
            public static Invoice Build(string number, string region)
            {
                var lines = Orders[number];
                var subtotal = 0m;
                foreach (var line in lines)
                    subtotal += line.Quantity * line.UnitPrice;
                var discount = VolumeDiscount(subtotal);
                var rate = TaxTable.FindRate(region);
                var tax = Math.Round((subtotal - discount) * rate, 2);
                return new Invoice(number, subtotal, discount, tax, subtotal - discount + tax);
            }

            /// <summary>Orders of 500 or more get 5% off, and orders of 1,000 or more 10%.</summary>
            private static decimal VolumeDiscount(decimal subtotal)
            {
                if (subtotal > 1000) return subtotal * 0.10m;
                if (subtotal > 500) return subtotal * 0.05m;
                return 0;
            }

            /// <summary>The practice app's orders, by number.</summary>
            public static readonly Dictionary<string, InvoiceLine[]> Orders = new()
            {
                ["SO-1041"] = [new("Desk lamp", 2, 35m), new("Cable tray", 5, 10m)],
                ["SO-1042"] = [new("Office chair", 2, 200m), new("Footrest", 4, 25m)],
                ["SO-1043"] = [new("Standing desk", 1, 600m), new("Monitor arm", 2, 75m)],
            };
        }

        public sealed record InvoiceLine(string Product, int Quantity, decimal UnitPrice);

        public sealed record Invoice(string Number, decimal Subtotal, decimal Discount, decimal Tax, decimal Total);

        """;

    private static async Task RecordSteppingAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var shell = stage.Shell;
        var debugger = shell.Debugger;
        // Off camera: the practice app built and running, its project open, with Invoices.cs in the editor.
        var exe = await GuideDeskAsync(stage, indexed: null);
        using var desk = await GuideDeskStartAsync(exe);
        _guideDeskRead = null;
        var folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe)!, "..", "..", ".."));
        var invoices = Path.Combine(folder, "Invoices.cs");
        var source = await File.ReadAllLinesAsync(invoices);
        int LineOf(string part) => Array.FindIndex(source, line => line.Contains(part, StringComparison.Ordinal)) + 1;
        var discountLine = LineOf("var discount = VolumeDiscount(subtotal);");
        var buildLine = LineOf("public static Invoice Build");
        var firstLine = LineOf("public static class Invoices");
        var lastLine = LineOf("return 0;") + 1;
        var runLine = Array.FindIndex(await File.ReadAllLinesAsync(Path.Combine(folder, "Program.cs")), line => line.Contains("public void Run(string command)", StringComparison.Ordinal)) + 1;
        foreach (var breakpoint in debugger.Breakpoints.ToList()) { debugger.SelectedBreakpoint = breakpoint; await debugger.RemoveBreakpointCommand.ExecuteAsync(null); }
        await debugger.ClearWatchesCommand.ExecuteAsync(null);
        debugger.ClearImmediateCommand.Execute(null);
        debugger.IsAttachExpanded = false;
        debugger.SelectedTab = 0;
        await shell.OpenDocumentAsync(invoices);
        await Idle();
        var layouts = shell.WindowLayouts;
        var rule = layouts.DebuggingLayout;
        layouts.DebuggingLayout = WpfStudio.App.Features.WindowLayouts.WindowLayoutsViewModel.DontSwitch;
        await Task.Delay(500);
        using var layout = GuideDebugLayout(stage);
        await Idle();
        var pane = recorder.Find<DebuggerPane>(view => view.IsVisible);
        var editor = GuideToolsEditor(stage);
        GuideDebugScroll(editor, firstLine - 1);
        shell.Status = "Ready";
        // The language service's reference counts and type hints come in over the first seconds.
        await Task.Delay(6000);
        await Idle();

        // The code, out to the editor's right edge where the inline values go, and the debugger pane beside it.
        Rect Code(int first, int last)
        {
            var surface = GuideToolsEditor(stage);
            var lines = XamlLines(stage, surface, first, last);
            var bounds = GuideToolsBounds(stage, surface);
            return new Rect(lines.X, lines.Y, Math.Max(lines.Width, bounds.Right - 24 - lines.X), lines.Height);
        }
        Rect Pane() => GuideToolsBounds(stage, pane);
        // The pane from its buttons down to the first rows of the open tab.
        Rect PaneTop(double height = 430) { var all = Pane(); return new Rect(all.X, all.Y, all.Width, Math.Min(all.Height, height)); }
        Rect Both(int first, int last) => Rect.Union(Code(first, last), PaneTop());
        Button PaneButton(string name) => GuideRecorder.Named<Button>(pane, name);
        TabItem Tab(string header) => Descendants<TabItem>(pane).First(tab => tab.Header as string == header);
        bool Shown(DebugFrame? before) =>
            debugger.IsStopped && debugger.SelectedFrame is { } frame && !ReferenceEquals(frame, before) && debugger.Locals.Count > 0
            && shell.ActiveDocument is { DebugInlineNotes: not null } document && string.Equals(document.State.Path, frame.Path, StringComparison.OrdinalIgnoreCase);
        // A step, shown once the debugger has stopped again and the editor shows the new values.
        async Task Step(string button, double weight = 1.2)
        {
            var before = debugger.SelectedFrame;
            var press = PaneButton(button);
            await recorder.Click(press, () =>
            {
                press.Command.Execute(null);
                GuidePumpUntil(() => Shown(before), 60, () => $"the step: {debugger.Status}");
                GuidePump(700);
                GuideDebugScroll(GuideToolsEditor(stage), firstLine - 1);
            }, weight);
        }

        try
        {
            recorder.Beat("Step through code in a running app",
                "Step through code in a running app. Attach the debugger, stop where a value goes wrong, and follow it line by line, without restarting the app.");
            recorder.Focus(Code(firstLine, lastLine));
            await recorder.Hold(2.5);

            recorder.Beat("Choose Debug › Attach to process…, pick the app, and choose Attach.",
                "A customer says order S O 1042 came to exactly 500, and got no discount. The practice app that made the invoice is still running. Choose Debug, then Attach to process, pick the app from the list, and choose Attach.");
            await GuideMenuPathAsync(recorder, "_Debug", "Attach to process…");
            await Idle();
            var expander = Descendants<Expander>(pane).First(item => item.Header as string == "Attach to a process / debugging options");
            var header = Descendants<ToggleButton>(expander).First();
            recorder.Focus(PaneTop(300));
            await recorder.Click(header, () =>
            {
                expander.IsExpanded = true;
                GuidePumpUntil(() => !debugger.RefreshProcessesCommand.IsRunning, 60, () => "the process list");
                // The list holds every process on this computer: only the practice app is kept, as a search for it would leave.
                typeof(DebuggerViewModel).GetProperty(nameof(DebuggerViewModel.Processes))!.SetValue(debugger, new[] { new AttachableProcess(desk.Id, "OrderDesk") });
                GuidePump(300);
            }, 0.6);
            var list = GuideRecorder.Named<ComboBox>(pane, "Process to attach to");
            await recorder.Click(list, () => { list.IsDropDownOpen = true; GuidePump(400); }, 0.6);
            var item = recorder.FindAll<ComboBoxItem>(entry => ItemsControl.ItemsControlFromItemContainer(entry) == list).Single();
            await recorder.Click(item, () => { debugger.SelectedProcess = debugger.Processes.Single(); list.IsDropDownOpen = false; GuidePump(400); }, 0.8);
            var attach = PaneButton("Attach");
            await recorder.Click(attach, () =>
            {
                attach.Command.Execute(null);
                GuidePumpUntil(() => debugger.IsActive && debugger.Status == "Running", 60, () => $"the debugger to attach: {debugger.Status} {debugger.Error}");
                GuidePump(600);
            }, 1);
            await recorder.Click(header, () => { expander.IsExpanded = false; GuidePump(400); }, 0.6);
            await recorder.Hold(1);

            recorder.Beat("Click the margin beside a line to set a breakpoint there, or press F9.",
                "In Invoices dot C S, click the margin beside the line that works out the discount, or press F9 on it. The circle is solid: the breakpoint is bound in the running app.");
            recorder.Focus(Code(firstLine, lastLine));
            using (var mark = GuideDebugGutterMark(GuideToolsEditor(stage), discountLine))
            {
                await recorder.Click(mark.Span, () =>
                {
                    shell.ActiveDocument!.ToggleBreakpoint(discountLine);
                    GuidePumpUntil(() => debugger.Breakpoints.Any(breakpoint => breakpoint.Line == discountLine && breakpoint.Status == "Bound"), 30, () => "the breakpoint to bind");
                    GuidePump(500);
                }, 1.5);
            }
            await recorder.Hold(1);

            recorder.Beat("When the app runs that line, it stops there: the arrow marks the next line to run.",
                "Now the app builds that order's invoice again, and stops on the breakpoint, before the line runs. The arrow in the margin marks the next line to run.");
            recorder.Focus(Both(firstLine, lastLine));
            await recorder.Hold(0.8);
            await desk.SendAsync("invoice SO-1042", wait: false);
            await recorder.Until(() => Shown(null), "the first stop", 60);
            GuideDebugScroll(GuideToolsEditor(stage), firstLine - 1);
            await recorder.Hold(2);

            recorder.Beat("Inline values show each variable after the lines that use it; Locals lists them all.",
                "Each variable's value shows after the lines that use it, and Locals lists them all. The subtotal is 500, as it should be. The discount is still 0, because this line has not run yet.");
            recorder.Focus(Code(buildLine, discountLine));
            await recorder.Hold(2.5);
            var locals = GuideRecorder.Named<TreeView>(pane, "Locals");
            recorder.Focus(Rect.Union(Code(buildLine, discountLine), GuideToolsBounds(stage, locals)));
            await recorder.PointAt(locals, 2);

            recorder.Beat("Step into, F11, follows the call into VolumeDiscount.",
                "Choose Step into, or press F11, to follow the call into VolumeDiscount.");
            recorder.Focus(Both(firstLine, lastLine));
            await Step("Step into", 1.5);

            recorder.Beat("Step over, F10, runs one line at a time: 500 is not more than 500.",
                "Step over runs one line at a time. The comment says orders of 500 or more get five percent off, but the code asks for more than 500. So for this order it returns 0.");
            await Step("Step over", 1.2);
            await Step("Step over", 1.2);
            await Step("Step over", 2);

            recorder.Beat("Step out, Shift+F11, returns to Build. In Immediate, call the method to try other values.",
                "Step out returns to Build. In the Immediate window you can call the method yourself: for 500 it gives 0, and for 501 it gives a discount.");
            await Step("Step out", 1);
            var immediateTab = Tab("Immediate");
            await recorder.Click(immediateTab, () => { immediateTab.IsSelected = true; GuidePump(300); }, 0.5);
            var immediate = GuideRecorder.Named<TextBox>(pane, "Immediate expression");
            var evaluate = PaneButton("Evaluate");
            recorder.Focus(Both(firstLine, lastLine));
            foreach (var expression in new[] { "VolumeDiscount(500m)", "VolumeDiscount(501m)" })
            {
                await recorder.Type(immediate, expression, perFrame: 3);
                await recorder.Click(evaluate, () =>
                {
                    evaluate.Command.Execute(null);
                    GuidePumpUntil(() => debugger.ImmediateResults.Any(result => result.Name == expression), 30, () => "the result");
                    GuidePump(300);
                }, 1.5);
            }

            recorder.Beat("Add a watch to keep an expression in view as you step.",
                "Add a watch to keep an expression in view as you step: subtotal times 0.05 is the 25 this order should get off.");
            var watchesTab = Tab("Watches");
            await recorder.Click(watchesTab, () => { watchesTab.IsSelected = true; GuidePump(300); }, 0.5);
            var watchBox = Descendants<TextBox>((DependencyObject)watchesTab.Content).First(box => box.IsVisible);
            await recorder.Type(watchBox, "subtotal * 0.05m", perFrame: 3);
            var add = Descendants<Button>((DependencyObject)watchesTab.Content).First(button => button.IsVisible && button.Content as string == "Add");
            await recorder.Click(add, () =>
            {
                add.Command.Execute(null);
                GuidePumpUntil(() => debugger.Watches.Any(watch => watch.Name == "subtotal * 0.05m" && watch.Value == "25.00"), 30, () => "the watch");
                GuidePump(300);
            }, 2);

            recorder.Beat("Step over the call, then set discount = subtotal * 0.05m in Immediate to try the fix.",
                "Step over the call, and the discount is 0. To see what the rest of the invoice does with the right discount, assign it in the Immediate window, then step on: the tax is now worked out on 475.");
            await Step("Step over", 1.2);
            await recorder.Click(immediateTab, () => { immediateTab.IsSelected = true; GuidePump(300); }, 0.4);
            await recorder.Type(immediate, "discount = subtotal * 0.05m", perFrame: 3);
            await recorder.Click(evaluate, () =>
            {
                evaluate.Command.Execute(null);
                GuidePumpUntil(() => debugger.Locals.Any(local => local.Name == "discount" && local.Value == "25.00"), 30, () => "the new discount");
                GuidePump(500);
            }, 1.2);
            await Step("Step over", 0.8);
            await Step("Step over", 2);

            recorder.Beat("Choose a frame in the call stack to see the code that called this one, and its values.",
                "The call stack shows how the program got here. Choose Desk Run to see the line that called Build, with its own locals: the command the app was given. Then choose Build to come back.");
            var stackTab = Tab("Stack & locals");
            await recorder.Click(stackTab, () => { stackTab.IsSelected = true; GuidePump(300); }, 0.4);
            var stack = GuideRecorder.Named<ListBox>(pane, "Call stack");
            var build = debugger.Frames.First(frame => frame.Name.Contains("Invoices.Build", StringComparison.Ordinal));
            var run = debugger.Frames.First(frame => frame.Name.Contains("Desk.Run", StringComparison.Ordinal));
            recorder.Focus(Both(firstLine, lastLine));
            await recorder.Click(GuideContainer(stack, run), () =>
            {
                debugger.SelectedFrame = run;
                GuidePumpUntil(() => shell.ActiveDocument?.State.Path.EndsWith("Program.cs", StringComparison.OrdinalIgnoreCase) == true
                    && shell.ActiveDocument.DebugInlineNotes is not null && debugger.Locals.Any(local => local.Name == "command"), 30, () => "the caller");
                GuidePump(500);
                GuideDebugScroll(GuideToolsEditor(stage), runLine - 1);
                GuidePump(300);
            }, 0.6);
            var program = GuideToolsEditor(stage);
            recorder.Focus(Rect.Union(XamlLines(stage, program, runLine, run.Line + 1), PaneTop()));
            await recorder.Hold(2.5);
            await recorder.Click(GuideContainer(stack, build), () =>
            {
                debugger.SelectedFrame = build;
                GuidePumpUntil(() => shell.ActiveDocument?.State.Path.EndsWith("Invoices.cs", StringComparison.OrdinalIgnoreCase) == true
                    && shell.ActiveDocument.DebugInlineNotes is not null && debugger.Locals.Any(local => local.Name == "subtotal"), 30, () => "Build again");
                GuidePump(500);
                GuideDebugScroll(GuideToolsEditor(stage), firstLine - 1);
            }, 0.6);
            recorder.Focus(Both(firstLine, lastLine));
            await recorder.Hold(1.2);

            recorder.Beat("Give the breakpoint a condition, so it stops only when that is true.",
                "Give the breakpoint a condition, so it stops only for the orders that matter. With the caret on its line, choose Debug, then Breakpoint condition, and type subtotal at least 500. A dot in the circle marks the condition.");
            editor = GuideToolsEditor(stage);
            editor.TextArea.Caret.Line = discountLine;
            await Idle();
            await GuideMenuPathAsync(recorder, "_Debug", "Breakpoint condition…");
            await GuideWaitAsync(() => shell.Breakpoints.Settings.IsOpen, "the breakpoint settings");
            var settings = recorder.Find<BreakpointSettingsOverlay>(view => view.IsVisible);
            var card = GuideRecorder.Named<Border>(settings, "Breakpoint settings");
            recorder.Focus(card, 16);
            await recorder.Hold(0.6);
            await recorder.Type(GuideRecorder.Named<TextBox>(settings, "Condition expression"), "subtotal >= 500", perFrame: 3);
            await recorder.Hold(0.8);
            var save = Descendants<Button>(settings).First(button => button.IsVisible && button.Content as string == "Save");
            await recorder.Click(save, () =>
            {
                save.Command.Execute(null);
                GuidePumpUntil(() => !shell.Breakpoints.Settings.IsOpen && debugger.Breakpoints.Single().Condition == "subtotal >= 500", 30, () => "the condition");
                GuidePump(500);
            }, 0.4);
            recorder.Focus(Code(firstLine, lastLine));
            await recorder.Hold(2);

            recorder.Beat("Choose Continue, F5: the app runs on, and stops again only when the condition is true.",
                "Choose Continue, or press F5. The app runs on. It builds an invoice of 120 without stopping, then stops for an order of 750, which should get a discount.");
            recorder.Focus(Both(firstLine, lastLine));
            var resume = PaneButton("Continue");
            await recorder.Click(resume, () => { resume.Command.Execute(null); GuidePumpUntil(() => !debugger.IsStopped, 30, () => "the app to run on"); GuidePump(400); }, 1);
            if (await GuideDeskLineAsync(desk, 30) != "DONE") throw new InvalidOperationException("The invoice of SO-1042 did not finish.");
            await desk.SendAsync("invoice SO-1041", wait: false);
            if (await GuideDeskLineAsync(desk, 30) != "DONE" || debugger.IsStopped) throw new InvalidOperationException("The invoice of SO-1041 stopped.");
            await desk.SendAsync("invoice SO-1043", wait: false);
            await GuideDebugStoppedAsync(debugger, null, () => Shown(null));
            GuideDebugScroll(GuideToolsEditor(stage), firstLine - 1);
            recorder.Focus(Both(firstLine, lastLine));
            await recorder.Hold(3);

            recorder.Beat("Done? Continue, then Detach: the app keeps running, without the debugger.",
                "The fix is to ask for 500 or more. When you are done, choose Continue, then Detach. The app keeps running, without the debugger.");
            recorder.Focus(Both(firstLine, lastLine));
            await recorder.Click(resume, () => { resume.Command.Execute(null); GuidePumpUntil(() => !debugger.IsStopped, 30, () => "the app to run on"); GuidePump(400); }, 0.8);
            if (await GuideDeskLineAsync(desk, 30) != "DONE") throw new InvalidOperationException("The invoice of SO-1043 did not finish.");
            var detach = PaneButton("Detach");
            await recorder.Click(detach, () => { detach.Command.Execute(null); GuidePumpUntil(() => !debugger.IsActive, 30, () => "the debugger to detach"); GuidePump(500); }, 1);
            if (desk.Process.HasExited) throw new InvalidOperationException("The practice app ended with the debugger.");
            GuideDebugScroll(GuideToolsEditor(stage), firstLine - 1);
            recorder.Focus(Both(firstLine, lastLine));
            await recorder.Hold(2);
        }
        finally
        {
            // Off camera: no breakpoints, watches or results are left for the scenes after this one.
            if (shell.Breakpoints.Settings.IsOpen) shell.Breakpoints.Settings.CancelCommand.Execute(null);
            if (debugger.IsStopped) await debugger.ContinueCommand.ExecuteAsync(null);
            if (debugger.CanDetach) await debugger.DetachCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => !debugger.IsActive, "the debugger to detach", 60);
            foreach (var breakpoint in debugger.Breakpoints.ToList()) { debugger.SelectedBreakpoint = breakpoint; await debugger.RemoveBreakpointCommand.ExecuteAsync(null); }
            await debugger.ClearWatchesCommand.ExecuteAsync(null);
            debugger.ClearImmediateCommand.Execute(null);
            debugger.SelectedTab = 0;
            _guideDeskRead = null;
            layouts.DebuggingLayout = rule;
        }
    }

    /// <summary>Waits for the debugger to stop again, on a frame other than <paramref name="before"/>, with its locals read.</summary>
    private static async Task GuideDebugStoppedAsync(DebuggerViewModel debugger, DebugFrame? before, Func<bool>? shown = null, double seconds = 60)
    {
        await GuideWaitAsync(() => debugger.IsStopped && debugger.SelectedFrame is { } frame && !ReferenceEquals(frame, before) && debugger.Locals.Count > 0 && (shown?.Invoke() ?? true),
            "the debugger to stop", seconds);
        await Task.Delay(600);
        await Idle();
    }

    /// <summary>The practice app's next line of output, or "(nothing)" if it says nothing for that long.</summary>
    private static async Task<string> GuideDeskLineAsync(GuideDesk desk, double seconds)
    {
        // A read that timed out is still waiting on the stream, and a second one may not start: the next call takes its answer.
        var read = _guideDeskRead is { } pending && pending.Desk == desk ? pending.Line : desk.Process.StandardOutput.ReadLineAsync();
        _guideDeskRead = (desk, read);
        if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(seconds))) != read) return "(nothing)";
        _guideDeskRead = null;
        return await read ?? "(ended)";
    }

    private static (GuideDesk Desk, Task<string?> Line)? _guideDeskRead;

    /// <summary>Scrolls the editor so <paramref name="line"/> is its first line in view.</summary>
    private static void GuideDebugScroll(TextEditor editor, int line)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        editor.ScrollToVerticalOffset(view.GetVisualTopByDocumentLine(Math.Max(1, line)));
        editor.UpdateLayout();
        view.EnsureVisualLines();
    }

    /// <summary>An empty element over the breakpoint margin beside one line, where the pointer can go; disposing it takes it away.</summary>
    private static XamlTextMark GuideDebugGutterMark(EditorSurface editor, int number)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var margin = editor.TextArea.LeftMargins.OfType<FrameworkElement>().First(element => element.GetType().Name == "DebugMargin");
        var left = margin.TranslatePoint(new Point(0, 0), view).X;
        var top = view.GetVisualPosition(new TextViewPosition(number, 1), VisualYPosition.LineTop) - view.ScrollOffset;
        var bottom = view.GetVisualPosition(new TextViewPosition(number, 1), VisualYPosition.LineBottom) - view.ScrollOffset;
        var mark = new XamlTextMark(view, new Rect(left + 3, top.Y, 14, bottom.Y - top.Y));
        System.Windows.Documents.AdornerLayer.GetAdornerLayer(view)!.Add(mark);
        mark.UpdateLayout();
        return mark;
    }

    /// <summary>
    /// The Debugger docked beside the editor, in the pane of the WPF Explorer and Agents, with the Explorer and the bottom panes
    /// out of the way, until disposed: the code and the debugger's lists both get the window's whole height.
    /// </summary>
    private static IDisposable GuideDebugLayout(GuideStage stage)
    {
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        var anchorables = manager.Layout.Descendents().OfType<LayoutAnchorable>().ToList();
        var debuggerTool = anchorables.Single(item => item.ContentId == "Debugger");
        if (debuggerTool.IsAutoHidden) debuggerTool.ToggleAutoHide();
        var bottom = (LayoutAnchorablePane)debuggerTool.Parent;
        var place = bottom.Children.IndexOf(debuggerTool);
        var tools = anchorables.Single(item => item.ContentId == "WpfTools");
        if (tools.IsAutoHidden) tools.ToggleAutoHide();
        var side = (LayoutAnchorablePane)tools.Parent;
        var width = side.DockWidth;
        bottom.Children.Remove(debuggerTool);
        side.Children.Add(debuggerTool);
        debuggerTool.IsSelected = true;
        side.DockWidth = new GridLength(600);
        // Auto-hiding one anchorable takes its whole pane to the window's edge: the Explorer takes File Groups, Output the bottom panes.
        var hidden = anchorables.Where(item => item.ContentId is "Explorer" or "Output" && item.IsVisible && !item.IsAutoHidden).ToList();
        foreach (var item in hidden) if (!item.IsAutoHidden) item.ToggleAutoHide();
        return new GuideUndo(() =>
        {
            foreach (var item in hidden.Where(item => item.IsAutoHidden)) item.ToggleAutoHide();
            side.Children.Remove(debuggerTool);
            bottom.Children.Insert(Math.Min(place, bottom.Children.Count), debuggerTool);
            side.DockWidth = width;
            tools.IsSelected = true;
        });
    }
}
