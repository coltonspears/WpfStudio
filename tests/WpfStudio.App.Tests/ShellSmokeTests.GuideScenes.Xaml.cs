using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using AvalonDock;
using AvalonDock.Layout;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Features.BindingBuilder;
using WpfStudio.App.Features.BindingDiagnostics;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

/// <summary>The user guide's WPF and XAML scenes; see ShellSmokeTests.GuideScenes.cs for the shared helpers.</summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> XamlGuideScenes() => new()
    {
        ["binding"] = RecordBindingAsync,
        ["bindsource"] = RecordBindingSourceAsync,
        ["toolbox"] = RecordInsertControlAsync,
        ["split"] = RecordSplitPreviewAsync,
        ["bindings"] = RecordBrokenBindingAsync,
    };

    private static async Task RecordBindingAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var (document, editor) = await XamlPracticeAsync(stage, build: true);
        XamlTuckPanes(stage);
        await Idle();
        var text = document.State.Content;
        recorder.Beat("Build a binding",
            "Build a binding. The binding builder turns a binding into a form: you pick its source, its path, its mode and its format from lists, and see the markup before it is written.");
        GuideFocus(recorder, 24, XamlLines(stage, editor, 1, 26));
        await recorder.Hold(2.5);

        recorder.Beat("Put the caret in the count's Text binding, and choose WPF › Edit binding.",
            "Put the caret in the Text binding of the TextBlock that shows the count, and choose WPF, then Edit binding.");
        var count = text.IndexOf("{Binding Count}", StringComparison.Ordinal) + "{Binding ".Length;
        GuideFocus(recorder, 30, XamlLines(stage, editor, 17, 22));
        using (var mark = XamlMark(editor, count, "Count".Length))
            await recorder.Click(mark.Span, () => editor.Select(count, "Count".Length));
        await recorder.Hold(0.6);
        var form = await XamlEditBindingAsync(stage, recorder);
        var card = recorder.Named<Border>("Edit binding");

        recorder.Beat("The form reads the binding as written: its source, its path and the path's type.",
            "The form reads the binding as it is written. Its source is the data context, its path is Count, and the type underneath, int, comes from CounterViewModel.");
        var source = GuideRecorder.Named<ComboBox>(card, "Source");
        var path = GuideRecorder.Named<ComboBox>(card, "Path");
        var type = Descendants<TextBlock>(card).First(block => block.Text == form.PathTypeText);
        recorder.Focus(20, Descendants<TextBlock>(card).First(block => block.Text == "Edit binding"), source, path, type);
        await recorder.Hold(1.5);
        await recorder.PointAt(type, 1.5);

        recorder.Beat("Open Source to see where a value can come from. Keep Data context.",
            "Open Source to see where a value can come from: the data context, another element by its name, a relative source such as an ancestor, or a resource. Keep the data context.");
        recorder.Focus(20, source, path, GuideRecorder.Named<ComboBox>(card, "Mode"));
        await XamlLookAsync(recorder, source, 3);

        recorder.Beat("Open Path: the suggestions are CounterViewModel's properties, each with its type.",
            "Open Path. The suggestions are the properties of CounterViewModel, each with its type, read from your code as it is now. Choose Count.");
        recorder.Focus(20, path, GuideRecorder.Named<ComboBox>(card, "Mode"));
        await GuideChooseAsync(recorder, path, "Count", 1);
        await recorder.Hold(0.6);

        recorder.Beat("Mode and Update source start at the property's defaults. Keep them for a count.",
            "Mode and Update source start at the property's own defaults. A TextBlock's Text is one way by default, and a count you only show needs nothing more, so keep them.");
        var mode = GuideRecorder.Named<ComboBox>(card, "Mode");
        var update = GuideRecorder.Named<ComboBox>(card, "Update source trigger");
        recorder.Focus(20, mode, update, GuideRecorder.Named<ComboBox>(card, "Converter"));
        await XamlLookAsync(recorder, mode, 2.5);

        recorder.Beat("Type Orders: {0} as String format. The line below formats a sample number.",
            "Type Orders, a colon, and zero in braces as the string format. The line below it formats a sample number, so you can check the format before you apply it.");
        var format = GuideRecorder.Named<ComboBox>(card, "String format");
        var formatBox = (TextBox)format.Template.FindName("PART_EditableTextBox", format);
        var preview = GuideRecorder.Named<TextBox>(card, "Preview of the attribute");
        recorder.Focus(20, format, preview);
        await recorder.Type(formatBox, "Orders: ", perFrame: 2);
        await recorder.Type(formatBox, "{0}", perFrame: 3, replace: false);
        await recorder.Until(() => form.StringFormatSample.Length > 0, "the sample");
        var sample = Descendants<TextBlock>(card).First(block => block.Text == form.StringFormatSample);
        await recorder.PointAt(sample, 2);

        recorder.Beat("Check Preview: it is the attribute exactly as Apply writes it. Choose Apply.",
            "The preview is the attribute exactly as Apply will write it. Choose Apply.");
        var apply = GuideRecorder.Named<Button>(card, "Apply");
        recorder.Focus(20, preview, apply);
        await recorder.PointAt(preview, 2);
        await XamlApplyAsync(stage, recorder, editor, apply);

        recorder.Beat("The binding is written as one change; Ctrl+Z undoes it. Shift+F7 shows the result.",
            "The binding is written into the file as one change, so Control, Z undoes it. Press Shift, F7 to see the result: the count now reads Orders: 0.");
        GuideFocus(recorder, 30, XamlLines(stage, editor, 17, 22));
        await recorder.Hold(2);
        stage.Shell.ToggleSplitCommand.Execute(null);
        await GuideWaitAsync(() => document.Split is { HasLiveDesigner: true } && !stage.Shell.Designer.IsBusy && stage.Shell.Designer.IsCurrent, "the preview", 90);
        recorder.Focus((Rect?)null);
        await recorder.Hold(1);
        var surface = recorder.Find<PreviewSurface>();
        using (var line = XamlLineMark(editor, 19))
        {
            recorder.Focus(30, line.Span, surface);
            await recorder.Hold(3);
        }

        // Off camera: the practice file as it was.
        await XamlDiscardAsync(stage, document);
    }

    private static async Task RecordBindingSourceAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var (document, editor) = await XamlPracticeAsync(stage, build: true);
        XamlTuckPanes(stage);
        await Idle();
        var text = document.State.Content;
        await XamlForgetPathTypeAsync(stage, editor, text.IndexOf("{Binding Count}", StringComparison.Ordinal) + "{Binding ".Length);
        recorder.Beat("Bind to another element",
            "Bind to another element. A binding can read from something other than the data context: an element by its name, the element itself, or one that contains it, such as the window.");
        GuideFocus(recorder, 24, XamlLines(stage, editor, 1, 26));
        await recorder.Hold(2.5);

        recorder.Beat("Put the caret in the heading's Text, Open orders, and choose WPF › Edit binding.",
            "Put the caret in the heading's text, Open orders, and choose WPF, then Edit binding. A plain value starts a new binding, and the form says what Apply will replace.");
        var heading = text.IndexOf("\"Open orders\"", StringComparison.Ordinal) + 1;
        GuideFocus(recorder, 30, XamlLines(stage, editor, 17, 22));
        using (var mark = XamlMark(editor, heading, "Open orders".Length))
            await recorder.Click(mark.Span, () => editor.Select(heading, "Open orders".Length));
        await recorder.Hold(0.6);
        var form = await XamlEditBindingAsync(stage, recorder);
        var card = recorder.Named<Border>("Edit binding");
        var notes = Descendants<TextBlock>(card).First(block => block.Text == form.Notes);
        recorder.Focus(20, Descendants<TextBlock>(card).First(block => block.Text == "Edit binding"), GuideRecorder.Named<ComboBox>(card, "Path"), notes);
        await recorder.PointAt(notes, 2);

        recorder.Beat("Choose Relative source. An ancestor of type… is ready, with the window.",
            "Choose Relative source. It can be the element itself, or an ancestor of a given type, and the ancestor starts as the outermost element: the window.");
        var source = GuideRecorder.Named<ComboBox>(card, "Source");
        recorder.Focus(20, source, GuideRecorder.Named<ComboBox>(card, "Path"));
        await GuideChooseAsync(recorder, source, "Relative source", 1);
        var relative = GuideRecorder.Named<ComboBox>(card, "Relative to");
        var ancestor = GuideRecorder.Named<ComboBox>(card, "Ancestor type");
        var level = GuideRecorder.Named<NumberBox>(card, "Ancestor level");
        recorder.Focus(20, source, relative, ancestor, level);
        await XamlLookAsync(recorder, relative, 2);

        recorder.Beat("Open Ancestor type: the elements above the heading, nearest first. Keep Window.",
            "Open Ancestor type. It lists the elements above the heading in this file, nearest first. Keep Window, at level one: the nearest window.");
        recorder.Focus(20, relative, ancestor, GuideRecorder.Named<ComboBox>(card, "Path"));
        await GuideChooseAsync(recorder, ancestor, "Window", 1.2);

        recorder.Beat("Open Path: now the suggestions are Window's properties. Type Title.",
            "Open Path. The suggestions follow the source, so now they are the window's own properties, each with its type. Type Title, a string.");
        var path = GuideRecorder.Named<ComboBox>(card, "Path");
        await GuideWaitAsync(() => form.PathSuggestions.Count > 10, "the window's properties");
        recorder.Focus(20, path, GuideRecorder.Named<ComboBox>(card, "Mode"));
        await recorder.Click(path, () => path.IsDropDownOpen = true, 2.5);
        path.IsDropDownOpen = false;
        GuidePump(400);
        await GuideTypeAsync(recorder, path, "Title", perFrame: 1);
        await recorder.Until(() => form.PathTypeText.Length > 0, "the path's type");
        var type = Descendants<TextBlock>(card).First(block => block.Text == form.PathTypeText);
        recorder.Focus(20, path, type);
        await recorder.PointAt(type, 1.5);

        recorder.Beat("Check Preview, and choose Apply.",
            "The preview shows the binding with its relative source. Choose Apply.");
        var preview = GuideRecorder.Named<TextBox>(card, "Preview of the attribute");
        var apply = GuideRecorder.Named<Button>(card, "Apply");
        recorder.Focus(20, preview, apply);
        await recorder.PointAt(preview, 2);
        await XamlApplyAsync(stage, recorder, editor, apply);
        await recorder.Hold(0.8);

        recorder.Beat("Press Shift+F7: the heading now shows the window's title, Order desk.",
            "Press Shift, F7. In the preview, the heading now shows the window's title, Order desk.");
        GuideFocus(recorder, 30, XamlLines(stage, editor, 17, 22));
        await recorder.Hold(1.2);
        stage.Shell.ToggleSplitCommand.Execute(null);
        await GuideWaitAsync(() => document.Split is { HasLiveDesigner: true } && !stage.Shell.Designer.IsBusy && stage.Shell.Designer.IsCurrent, "the preview", 90);
        var surface = recorder.Find<PreviewSurface>();
        using (var line = XamlLineMark(editor, 18))
        {
            recorder.Focus(30, line.Span, surface);
            await recorder.Hold(3);
        }

        // Off camera: the practice file as it was.
        await XamlDiscardAsync(stage, document);
    }

    private static async Task RecordBrokenBindingAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var shell = stage.Shell;
        var (document, editor) = await XamlPracticeAsync(stage, build: true);
        XamlTuckPanes(stage, "Problems", "Output", "Designer");
        shell.ShowToolCommand.Execute("Problems");
        await Idle();
        var text = document.State.Content;
        recorder.Beat("Locate a broken binding",
            "Locate a broken binding. A path that matches nothing fails quietly in the running app, so WpfStudio checks each path against its source while you edit, and the preview shows where it breaks.");
        GuideFocus(recorder, 24, XamlLines(stage, editor, 1, 26));
        await recorder.Hold(2.5);

        recorder.Beat("Misspell Count as Cuont in the count's Text binding. A warning underlines it.",
            "Misspell Count as Cuont in the count's Text binding. Within a moment, a warning underlines the name.");
        var count = text.IndexOf("{Binding Count}", StringComparison.Ordinal) + "{Binding ".Length;
        // The code above the line too, so the camera keeps the analysis status under Problems out of view while it runs.
        GuideFocus(recorder, 30, XamlLines(stage, editor, 12, 19));
        using (var mark = XamlMark(editor, count, "Count".Length))
            await recorder.Click(mark.Span, () => editor.Select(count, "Count".Length));
        await XamlTypeAsync(recorder, editor, count, "Count".Length, "Cuont");
        await recorder.Until(() => document.Diagnostics.Any(issue => issue.Id == "XAMLBIND001"), "the warning");
        await recorder.Hold(1.5);

        recorder.Beat("Point at it: Cuont isn't a property of CounterViewModel. Did you mean Count?",
            "Point at it. The binding's source is CounterViewModel, which has no property called Cuont, and the warning suggests Count.");
        GuideFocus(recorder, 30, XamlLines(stage, editor, 12, 19));
        using (var mark = XamlMark(editor, count, "Cuont".Length))
            await XamlHoverAsync(recorder, editor, document, mark.Span, count + 2, 3.5);

        recorder.Beat("Problems lists it with its file and line. Double-click it to go there.",
            "Problems lists the warning with its file and line, and a double-click takes you to it.");
        var grid = recorder.Find<DataGrid>(table => ReferenceEquals(table.ItemsSource, shell.Problems.Visible));
        var issue = shell.Problems.Visible.First(problem => problem.Id == "XAMLBIND001");
        grid.ScrollIntoView(issue);
        await Idle();
        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(issue);
        recorder.Focus(row, 16);
        await recorder.Hold(1.5);
        await recorder.DoubleClick(row, () => { shell.Problems.Selected = issue; shell.NavigateDiagnosticCommand.Execute(issue); }, 1.5);

        recorder.Beat("Open View › XAML Designer. The preview has no count, and Diagnostics says why.",
            "Open the zammel designer. In its preview the count is missing, and the Diagnostics tab has the error WPF reported for the binding.");
        await shell.OpenDesignerCommand.ExecuteAsync(null);
        var designer = shell.Designer;
        await GuideWaitAsync(() => designer.IsCurrent && !designer.IsBusy && designer.Diagnostics.Any(item => item.BindingId is not null), "the designer", 90);
        XamlGrow(stage, "Designer", 470);
        designer.SelectedTabIndex = 2;
        await Idle();
        var pane = XamlDesignerPane(stage);
        var diagnostics = GuideRecorder.Named<ListBox>(pane, "Preview diagnostics list");
        var broken = designer.Diagnostics.First(item => item.BindingId is not null);
        diagnostics.ScrollIntoView(broken);
        await Idle();
        var surface = Descendants<PreviewSurface>(pane).First();
        recorder.Focus(20, surface, diagnostics);
        await recorder.Hold(3);

        recorder.Beat("Choose Explain binding. The steps show where the path stops: Cuont.",
            "Choose Explain binding. The Bindings tab shows the path one step at a time, and where it stops: Cuont, on CounterViewModel.");
        var item = (ListBoxItem)diagnostics.ItemContainerGenerator.ContainerFromItem(broken);
        var explain = Descendants<Button>(item).First(button => button.IsVisible && button.Content as string == "Explain binding");
        recorder.Focus(20, explain, item);
        await recorder.Hold(0.8);
        await recorder.Click(explain, () =>
        {
            GuideInvoke(explain, wait: 0);
            XamlPumpUntil(() => designer.BindingExplanation.Available && designer.BindingDeclarations.Selected is { } declaration
                && designer.BindingDeclarations.ShowSourceCommand.CanExecute(declaration), 20_000);
            var panel = Descendants<BindingExplanationPanel>(pane).First(panel => panel.IsVisible);
            recorder.Focus(0, panel, GuideRecorder.Named<Button>(pane, "Show binding XAML"));
        }, 2.5);
        // Down to the path's steps, as a scroll of the panel.
        var steps = Descendants<Expander>(pane).First(expander => expander.IsVisible && expander.Header as string == "Cached path steps");
        var details = GuideRecorder.Named<ScrollViewer>(pane, "Binding explanation details");
        details.ScrollToVerticalOffset(details.VerticalOffset + steps.TranslatePoint(new Point(0, 0), details).Y - 120);
        await Idle();
        await recorder.Hold(3);

        recorder.Beat("Choose Show binding XAML to select it in the editor, and correct it to Count.",
            "Choose Show binding zammel, and the editor selects the binding the preview used. Correct the name to Count.");
        var show = GuideRecorder.Named<Button>(pane, "Show binding XAML");
        recorder.Focus(show, 30);
        await recorder.Click(show, 0.8);
        await recorder.Until(() => document.SelectedText.StartsWith("{Binding Cuont", StringComparison.Ordinal), "the binding to be selected");
        // The code above the line, so the camera stays clear of the preview while it updates.
        GuideFocus(recorder, 8, XamlLines(stage, editor, 15, 19));
        await recorder.Hold(1.2);
        await XamlTypeAsync(recorder, editor, count, "Cuont".Length, "Count");
        await GuideWaitAsync(() => document.Diagnostics.All(item => item.Id != "XAMLBIND001") && designer.IsCurrent && !designer.IsBusy
            && designer.Diagnostics.All(item => item.BindingId is null) && designer.BindingExplanation.Available, "the fix", 90);

        recorder.Beat("The warning clears, and the preview shows the count again.",
            "The warning clears, and the preview shows the count again.");
        details.ScrollToHome();
        await Idle();
        using (var line = XamlLineMark(editor, 19))
        {
            recorder.Focus(16, line.Span, surface, details);
            await recorder.Hold(3.5);
        }

        // Off camera.
        await XamlDiscardAsync(stage, document);
    }

    private static async Task RecordInsertControlAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var shell = stage.Shell;
        var (document, editor) = await XamlPracticeAsync(stage, build: true);
        XamlTuckPanes(stage);
        await Idle();
        var text = document.State.Content;
        recorder.Beat("Insert a control",
            "Insert a control. Insert control lists WPF's controls and common layouts, and writes the one you pick with its bindings filled in from your view model.");
        GuideFocus(recorder, 24, XamlLines(stage, editor, 1, 26));
        await recorder.Hold(2.5);

        recorder.Beat("Put the caret after the Review button, and choose WPF › Insert control.",
            "Put the caret at the end of the Review button's line, inside the StackPanel that holds the buttons, and choose WPF, then Insert control.");
        var review = editor.Document.GetLineByOffset(text.IndexOf("Content=\"Review\"", StringComparison.Ordinal));
        GuideFocus(recorder, 30, XamlLines(stage, editor, 18, 24));
        using (var mark = XamlMark(editor, review.EndOffset - 2, 2))
            await recorder.Click(mark.Span, () => editor.Select(review.EndOffset, 0));
        await recorder.Hold(0.6);
        var palette = shell.XamlToolbox;
        await XamlMenuAsync(recorder, "Insert control…", () => palette.IsOpen && palette.Rows.Count > 0 && !palette.BindingNote.EndsWith('…'));
        await recorder.Hold(1.5);

        recorder.Beat("Type button. The right side shows the XAML it will insert.",
            "Type button to narrow the list. The right side shows the zammel it will insert.");
        var search = recorder.Named<TextBox>("Search controls");
        var list = recorder.Named<ListBox>("Controls");
        var preview = recorder.Named<TextBox>("XAML that will be inserted");
        recorder.Focus(16, search, list, preview);
        await recorder.Type(search, "button", perFrame: 2);
        await GuideWaitAsync(() => palette.Selected?.Control.Id == "Button", "the button to be selected");
        await recorder.Hold(1.5);

        recorder.Beat("The command is CounterViewModel's IncrementCommand, not a placeholder.",
            "Check the proposed binding. The note at the bottom says the bindings use the properties of CounterViewModel, so the command is IncrementCommand, not a placeholder.");
        var note = Descendants<TextBlock>(stage.Window).First(block => block.IsVisible && block.Text == palette.BindingNote);
        recorder.Focus(16, preview, note);
        await recorder.PointAt(preview, 1.5);
        await recorder.PointAt(note, 2);

        recorder.Beat("Press Enter. Its text is selected: type Add another, then press Tab.",
            "Press Enter to insert it. Its text is selected, so type Add another, then press Tab to move on to the command.");
        await palette.InsertCommand.ExecuteAsync(null);
        await GuideWaitAsync(() => !palette.IsOpen && document.State.Content.Contains("IncrementCommand}\" />", StringComparison.Ordinal)
            && document.State.Content.Length > text.Length, "the button");
        var line = editor.Document.GetLineByOffset(editor.CaretOffset).LineNumber;
        GuideFocus(recorder, 30, XamlLines(stage, editor, line - 7, line + 3));
        await recorder.Hold(1.2);
        foreach (var chunk in new[] { "Ad", "d ", "an", "ot", "her" })
        {
            editor.TextArea.PerformTextInput(chunk);
            await recorder.Hold(0.25, "type");
        }
        await recorder.Hold(0.6);
        XamlPress(editor, Key.Tab);
        await recorder.Hold(1.5);

        recorder.Beat("Press Enter to finish. Shift+F7 shows the new button beside the others.",
            "Press Enter to finish, and press Shift, F7 to see the new button beside the others.");
        GuideFocus(recorder, 30, XamlLines(stage, editor, line - 7, line + 3));
        XamlPress(editor, Key.Enter);
        await recorder.Hold(1.2);
        shell.ToggleSplitCommand.Execute(null);
        await GuideWaitAsync(() => document.Split is { HasLiveDesigner: true } && !shell.Designer.IsBusy && shell.Designer.IsCurrent, "the preview", 90);
        var surface = recorder.Find<PreviewSurface>();
        using (var added = XamlLineMark(editor, line))
        {
            recorder.Focus(24, added.Span, surface);
            await recorder.Hold(3);
        }

        // Off camera: the practice file as it was.
        await XamlDiscardAsync(stage, document);
    }

    private static async Task RecordSplitPreviewAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var shell = stage.Shell;
        var designer = shell.Designer;
        var (document, editor) = await XamlPracticeAsync(stage, build: true);
        XamlTuckPanes(stage);
        await Idle();
        var text = document.State.Content;
        recorder.Beat("Preview XAML beside its source",
            "Preview zammel beside its source. A split shows the view your markup makes next to the markup itself, and the view follows your edits.");
        GuideFocus(recorder, 24, XamlLines(stage, editor, 1, 26));
        await recorder.Hold(2.5);

        recorder.Beat("Build the project once, then press Shift+F7 to split the document.",
            "Build the project once, so that its types are known, then press Shift, F7 to split the document.");
        await recorder.Hold(1.2);
        shell.ToggleSplitCommand.Execute(null);
        await GuideWaitAsync(() => document.Split is { HasLiveDesigner: true } && !designer.IsBusy && designer.IsCurrent, "the preview", 90);
        recorder.Focus((Rect?)null);
        await recorder.Hold(2.5);

        recorder.Beat("Compare the view with its markup: the heading, the count and the two buttons.",
            "Compare the view with its markup: the heading, the count from the view model, and the two buttons.");
        var surface = recorder.Find<PreviewSurface>();
        var first = editor.Document.GetLineByNumber(18);
        var last = editor.Document.GetLineByNumber(23);
        using (var markup = XamlMark(editor, first.Offset, last.EndOffset - first.Offset))
        {
            recorder.Focus(20, markup.Span, surface);
            await recorder.PointAt(markup.Span, 1.5);
            await recorder.PointAt(surface, 2);
        }

        recorder.Beat("Edit the markup, and the view follows: rename the heading Orders to ship.",
            "Edit the markup, and the view follows it. Rename the heading Orders to ship.");
        var heading = text.IndexOf("Open orders", StringComparison.Ordinal);
        using (var line = XamlLineMark(editor, 18))
        using (var mark = XamlMark(editor, heading, "Open orders".Length))
        {
            recorder.Focus(20, line.Span, surface);
            await recorder.Click(mark.Span, () => editor.Select(heading, "Open orders".Length), 1);
        }
        var before = designer.Image;
        editor.Document.Replace(heading, "Open orders".Length, "Orders to ship");
        editor.Select(heading + "Orders to ship".Length, 0);
        await GuideWaitAsync(() => !ReferenceEquals(designer.Image, before) && designer.IsCurrent && !designer.IsBusy && !designer.ShowCanvasNotice, "the preview to follow", 60);
        // The heading's selection outline and its label would cover the new text.
        designer.SelectedNode = null;
        await Idle();
        await recorder.Hold(3);

        recorder.Beat("Choose Turn the split to stack them. Open designer adds the outline and inspector.",
            "Choose Turn the split to put the view under the markup. Open designer, beside it, adds the full outline and inspector.");
        var turn = recorder.Named<Button>("Turn the split");
        var open = recorder.Named<Button>("Open the full designer");
        recorder.Focus(30, turn, open);
        await recorder.Click(turn, () =>
        {
            GuideInvoke(turn, wait: 0);
            XamlPumpUntil(() => designer.IsCurrent && !designer.IsBusy, 20_000);
            recorder.Focus((Rect?)null);
        }, 2);
        await recorder.PointAt(recorder.Named<Button>("Open the full designer"), 2);

        // Off camera: the split as it was, and the practice file.
        GuideInvoke(recorder.Named<Button>("Turn the split"), wait: 400);
        await XamlDiscardAsync(stage, document);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Presses a key in the editor, as the keyboard would.</summary>
    private static void XamlPress(EditorSurface editor, Key key)
    {
        var area = editor.TextArea;
        var source = PresentationSource.FromVisual(area) ?? throw new InvalidOperationException("The editor is not shown.");
        var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        area.RaiseEvent(down);
        if (!down.Handled) area.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent });
        GuidePump(100);
    }

    /// <summary>
    /// The practice WPF project, restored and built off camera (so its view model's members and its preview are known) and loaded, with
    /// MainWindow.xaml open in front and analysed.
    /// </summary>
    private static async Task<(EditorViewModel Document, EditorSurface Editor)> XamlPracticeAsync(GuideStage stage, bool build = false)
    {
        var shell = stage.Shell;
        var folder = Path.Combine(stage.Practice, "OrderDesk");
        var project = Path.Combine(folder, "CounterApp.csproj");
        var loaded = string.Equals(shell.Workspace?.Path, project, StringComparison.OrdinalIgnoreCase);
        if (!loaded)
        {
            var restored = await new BuildService().RunAsync(new(project, BuildOperation.Restore));
            if (restored.ExitCode != 0) throw new InvalidOperationException("The practice project did not restore.");
        }
        // Built before it loads, so the workspace does not see its files change.
        if (build && !File.Exists(Path.Combine(folder, "bin", "Debug", "net10.0-windows", "CounterApp.dll")))
        {
            var built = await new BuildService().RunAsync(new(project, BuildOperation.Build));
            if (built.ExitCode != 0) throw new InvalidOperationException("The practice project did not build.");
            if (loaded) await GuideWaitAsync(() => !shell.IsProjectModelRefreshing, "the project model");
        }
        if (!loaded) await LoadSettledWorkspaceAsync(shell, project);
        var view = Path.Combine(folder, "MainWindow.xaml");
        await shell.OpenDocumentAsync(view);
        await Idle();
        var document = shell.ActiveDocument ?? throw new InvalidOperationException("MainWindow.xaml did not open.");
        await document.RefreshAnalysisAsync();
        await Idle();
        var editor = Descendants<EditorSurface>(stage.Window).Single(surface => ReferenceEquals(surface.ViewModel, document));
        editor.ScrollToHome();
        editor.Select(0, 0);
        shell.Status = "Ready";
        await Idle();
        return (document, editor);
    }

    /// <summary>
    /// Off camera: the binding builder keeps showing the type of the path it last showed when it opens again on a path with none, as it is
    /// not told that the type went away. Opening it on a typed path and clearing the path tells it.
    /// </summary>
    private static async Task XamlForgetPathTypeAsync(GuideStage stage, EditorSurface editor, int offset)
    {
        var form = stage.Shell.BindingBuilder;
        editor.Select(offset, 0);
        await stage.Shell.EditBindingCommand.ExecuteAsync(null);
        await GuideWaitAsync(() => form.IsOpen && form.PathType is not null, "the path's type");
        form.Path = "";
        await GuideWaitAsync(() => form.PathType is null, "the type to clear");
        form.CancelCommand.Execute(null);
        await Idle();
        editor.Select(0, 0);
        stage.Shell.Status = "Ready";
        await Idle();
    }

    /// <summary>Chooses Apply, the camera going back to the code as the form closes.</summary>
    private static async Task XamlApplyAsync(GuideStage stage, GuideRecorder recorder, EditorSurface editor, Button apply)
    {
        var form = stage.Shell.BindingBuilder;
        await recorder.Click(apply, () =>
        {
            GuideInvoke(apply, wait: 0);
            XamlPumpUntil(() => !form.IsOpen, 10_000);
            GuideFocus(recorder, 30, XamlLines(stage, editor, 17, 22));
        }, 0.6);
    }

    /// <summary>Lets the window work until <paramref name="condition"/> holds, for a click whose result should be its frame.</summary>
    private static void XamlPumpUntil(Func<bool> condition, int milliseconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > milliseconds) throw new TimeoutException("The window did not finish in time.");
            GuidePump(50);
        }
        GuidePump(100);
    }

    /// <summary>Off camera: closes the practice file without its changes, so the next scene opens it as it is on disk.</summary>
    private static async Task XamlDiscardAsync(GuideStage stage, EditorViewModel document)
    {
        if (document.Split is { IsSplit: true }) stage.Shell.ToggleSplitCommand.Execute(null);
        await Idle();
        await stage.Shell.CloseDocumentAsync(document, discardChanges: true);
        await Idle();
    }

    /// <summary>Pins every tool window away but the ones named, so the document has the window's width.</summary>
    private static void XamlTuckPanes(GuideStage stage, params string[] keep)
    {
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        foreach (var anchorable in manager.Layout.Descendents().OfType<LayoutAnchorable>().ToList())
            if (anchorable.IsVisible && !anchorable.IsAutoHidden && !keep.Contains(anchorable.ContentId)) anchorable.ToggleAutoHide();
    }

    /// <summary>Makes the docked group that holds a tool window this tall.</summary>
    private static void XamlGrow(GuideStage stage, string contentId, double height)
    {
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        var anchorable = manager.Layout.Descendents().OfType<LayoutAnchorable>().First(item => item.ContentId == contentId);
        if (anchorable.Parent is LayoutAnchorablePane group) group.DockHeight = new GridLength(height);
    }

    private static FrameworkElement XamlDesignerPane(GuideStage stage)
    {
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        return (FrameworkElement)manager.Layout.Descendents().OfType<LayoutAnchorable>().First(item => item.ContentId == "Designer").Content;
    }

    /// <summary>Opens WPF › Edit binding… from the window's menu and waits for the form and its path suggestions.</summary>
    private static async Task<BindingBuilderViewModel> XamlEditBindingAsync(GuideStage stage, GuideRecorder recorder)
    {
        var form = stage.Shell.BindingBuilder;
        await XamlMenuAsync(recorder, "Edit binding…", () => form.IsOpen && recorder.FindAll<Border>(border => XamlName(border) == "Edit binding").Any()
            && (form.PathSuggestions.Count > 0 || form.PathNote.Length > 0));
        await recorder.Hold(1);
        return form;
    }

    /// <summary>Chooses an item of the WPF menu, and keeps the frame once what it opens is <paramref name="ready"/>, the whole window in view.</summary>
    private static async Task XamlMenuAsync(GuideRecorder recorder, string header, Func<bool> ready)
    {
        var wpf = recorder.Find<MenuItem>(item => item.Header as string == "_WPF");
        recorder.Focus(wpf, 60);
        await recorder.Click(wpf, 0.5);
        var item = recorder.Find<MenuItem>(menu => menu.Header as string == header);
        recorder.Focus(30, wpf, item);
        await recorder.Hold(0.8);
        await recorder.Click(item, () =>
        {
            GuideInvoke(item, wait: 0);
            wpf.IsSubmenuOpen = false;
            GuidePump(400);
            XamlPumpUntil(ready, 30_000);
            recorder.Focus((Rect?)null);
        }, 0.3);
    }

    /// <summary>Opens a drop-down list to show its choices, then closes it on the choice it had.</summary>
    private static async Task XamlLookAsync(GuideRecorder recorder, ComboBox box, double weight)
    {
        await recorder.Click(box, () => box.IsDropDownOpen = true, weight);
        var kept = recorder.FindAll<ComboBoxItem>(item => ItemsControl.ItemsControlFromItemContainer(item) == box && item.IsSelected).First();
        await recorder.Click(kept, () => { box.IsDropDownOpen = false; GuidePump(400); }, 0.6);
    }

    private static string XamlName(DependencyObject element) => System.Windows.Automation.AutomationProperties.GetName(element);

    /// <summary>The lines of the editor from <paramref name="first"/> to <paramref name="last"/>, from the line numbers to as far as their text reaches, in the window's units.</summary>
    private static Rect XamlLines(GuideStage stage, EditorSurface editor, int first, int last)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var root = (UIElement)stage.Window.Content;
        Rect? area = null;
        for (var number = first; number <= last; number++)
        {
            var line = editor.Document.GetLineByNumber(number);
            var start = view.GetVisualPosition(new TextViewPosition(number, 1), VisualYPosition.LineTop) - view.ScrollOffset;
            var end = view.GetVisualPosition(new TextViewPosition(number, line.Length + 1), VisualYPosition.LineBottom) - view.ScrollOffset;
            var rect = new Rect(view.TranslatePoint((Point)start, root), view.TranslatePoint((Point)end, root));
            area = area is { } union ? Rect.Union(union, rect) : rect;
        }
        var found = area!.Value;
        var left = editor.TranslatePoint(new Point(0, 0), root).X;
        return new Rect(new Point(left, found.Top), found.BottomRight);
    }

    /// <summary>An empty element over one line's text, to focus on it beside other elements.</summary>
    private static XamlTextMark XamlLineMark(EditorSurface editor, int number)
    {
        var line = editor.Document.GetLineByNumber(number);
        var text = editor.Document.GetText(line);
        var indent = text.Length - text.TrimStart().Length;
        return XamlMark(editor, line.Offset + indent, line.Length - indent);
    }

    /// <summary>An empty element over a span of the editor's text, where the pointer can go; disposing it takes it away.</summary>
    private static XamlTextMark XamlMark(EditorSurface editor, int offset, int length)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var from = editor.Document.GetLocation(offset);
        var to = editor.Document.GetLocation(offset + length);
        var start = view.GetVisualPosition(new TextViewPosition(from), VisualYPosition.LineTop) - view.ScrollOffset;
        var end = view.GetVisualPosition(new TextViewPosition(to), VisualYPosition.LineBottom) - view.ScrollOffset;
        var mark = new XamlTextMark(view, new Rect((Point)start, (Point)end));
        AdornerLayer.GetAdornerLayer(view)!.Add(mark);
        mark.UpdateLayout();
        return mark;
    }

    private sealed class XamlTextMark : Adorner, IDisposable
    {
        private readonly Canvas _canvas = new() { IsHitTestVisible = false };

        public XamlTextMark(UIElement view, Rect area) : base(view)
        {
            IsHitTestVisible = false;
            Span = new Border { Width = Math.Max(1, area.Width), Height = Math.Max(1, area.Height), IsHitTestVisible = false };
            Canvas.SetLeft(Span, area.X);
            Canvas.SetTop(Span, area.Y);
            _canvas.Children.Add(Span);
            AddVisualChild(_canvas);
        }

        public FrameworkElement Span { get; }
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _canvas;

        protected override Size MeasureOverride(Size constraint)
        {
            _canvas.Measure(constraint);
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _canvas.Arrange(new Rect(finalSize));
            return finalSize;
        }

        public void Dispose() => AdornerLayer.GetAdornerLayer(AdornedElement)?.Remove(this);
    }

    /// <summary>Replaces <paramref name="remove"/> characters of the editor at <paramref name="at"/> with <paramref name="text"/>, a few characters a frame.</summary>
    private static async Task XamlTypeAsync(GuideRecorder recorder, EditorSurface editor, int at, int remove, string text, int perFrame = 1)
    {
        editor.Select(at, remove);
        await recorder.Hold(0.5);
        editor.Document.Replace(at, remove, "");
        for (var done = 0; done < text.Length; done += perFrame)
        {
            var chunk = text.Substring(done, Math.Min(perFrame, text.Length - done));
            editor.Document.Insert(at + done, chunk);
            editor.Select(at + done + chunk.Length, 0);
            await recorder.Hold(0.12 * perFrame, "type");
        }
    }

    /// <summary>Points at a span of the editor and shows the hover card the editor opens there: its XAML details and diagnostics.</summary>
    private static async Task XamlHoverAsync(GuideRecorder recorder, EditorSurface editor, EditorViewModel document, FrameworkElement span, int offset, double weight)
    {
        await recorder.PointAt(span, 0.5);
        var xaml = await document.HoverAsync(offset);
        var parts = new HoverParts(null, null, xaml?.Text, document.DiagnosticsAt(offset));
        // As EditorHover dresses it.
        var chrome = new Border
        {
            Child = new Border { Child = new HoverCard(editor).Build(parts) },
            Padding = new Thickness(10, 8, 10, 8),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 2, 8, 8),
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.28, Direction = 270 },
        };
        chrome.SetResourceReference(Border.BackgroundProperty, "RaisedBrush");
        chrome.SetResourceReference(Border.BorderBrushProperty, "StrongBorderBrush");
        var popup = new Popup { PlacementTarget = span, Placement = PlacementMode.Bottom, AllowsTransparency = true, PopupAnimation = PopupAnimation.None, Child = chrome };
        popup.IsOpen = true;
        await Idle();
        recorder.Focus(30, span, chrome);
        await recorder.Hold(weight);
        popup.IsOpen = false;
    }
}
