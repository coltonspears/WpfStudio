using WpfStudio.App.Features.WindowLayouts;
using WpfStudio.Core.Layout;

namespace WpfStudio.Shell.Tests;

/// <summary>Named window layouts against a window that is only its serialised arrangement; the real window is checked in the App smoke test.</summary>
public sealed class WindowLayoutShellTests
{
    private const string DefaultLayout = """
        <LayoutRoot>
          <RootPanel Orientation="Vertical">
            <LayoutPanel Orientation="Horizontal">
              <LayoutAnchorablePane DockWidth="264"><LayoutAnchorable Title="Solution Explorer" ContentId="Explorer" IsSelected="true" /></LayoutAnchorablePane>
              <LayoutDocumentPane><LayoutDocument Title="Start" ContentId="Welcome" /></LayoutDocumentPane>
            </LayoutPanel>
            <LayoutAnchorablePane DockHeight="230">
              <LayoutAnchorable Title="Output" ContentId="Output" IsSelected="true" />
              <LayoutAnchorable Title="Problems" ContentId="Problems" />
              <LayoutAnchorable Title="Debugger" ContentId="Debugger" />
            </LayoutAnchorablePane>
          </RootPanel>
          <FloatingWindows />
          <Hidden />
        </LayoutRoot>
        """;

    /// <summary>The window: what it shows is the last arrangement applied, and a test edits it as a person would by dragging panes.</summary>
    private sealed class FakeWindow : IWindowLayoutSurface
    {
        public string Current { get; set; } = WindowLayoutShellTests.DefaultLayout;
        public int Applied { get; private set; }
        public string? DefaultLayout => WindowLayoutShellTests.DefaultLayout;
        public string? CaptureLayout() => Current;

        public bool ApplyLayout(string layout)
        {
            Current = layout;
            Applied++;
            return true;
        }
    }

    private static string WithDocuments(string layout, params string[] paths) =>
        layout.Replace("<LayoutDocument Title=\"Start\" ContentId=\"Welcome\" />", string.Concat(paths.Select(path => $"<LayoutDocument Title=\"{Path.GetFileName(path)}\" ContentId=\"{path}\" />")), StringComparison.Ordinal);

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Still waiting for " + what);
            await Task.Delay(10);
        }
    }

    [Fact]
    public Task SavingAsAndApplyingALayoutBringsItsPanesBackAndKeepsTheOpenTabs() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var shell = context.Shell;
        var layouts = shell.WindowLayouts;
        var window = new FakeWindow { Current = WithDocuments(DefaultLayout, "a.cs") };
        layouts.Attach(window);
        Assert.Equal(["_1 Default", "_2 Debugging", "_3 Focus"], layouts.Layouts.Select(layout => layout.Header));

        await layouts.SaveAsCommand.ExecuteAsync(null);
        var dialog = layouts.Dialog;
        Assert.True(dialog.IsOpen && dialog.IsSavingAs);
        Assert.True(shell.Designer.IsOverlayOpen);
        Assert.Equal("My layout", dialog.Name);
        dialog.Name = "default";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Contains("Default", dialog.Error, StringComparison.Ordinal);
        dialog.Name = "  Code_review ";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.False(dialog.IsOpen);
        Assert.False(shell.Designer.IsOverlayOpen);
        Assert.Equal("Layout saved as Code_review", shell.Status);
        Assert.Equal(["Default", "Debugging", "Focus", "Code_review"], layouts.Catalog.Names);
        Assert.Equal("_4 Code__review", layouts.Layouts[3].Header);
        Assert.Equal("Apply layout 4: Code_review", layouts.Layouts[3].PaletteLabel);

        // Every pane hidden, and another tab opened since.
        window.Current = WithDocuments(WindowLayoutXml.WithToolsHidden(DefaultLayout), "a.cs", "b.cs");
        Assert.Empty(WindowLayoutXml.VisibleTools(window.Current));
        await layouts.ApplyCommand.ExecuteAsync("CODE_REVIEW");
        Assert.Equal(["Explorer", "Output", "Problems", "Debugger"], WindowLayoutXml.VisibleTools(window.Current));
        Assert.Equal(["a.cs", "b.cs"], WindowLayoutXml.Documents(window.Current));
        Assert.Equal("Code_review layout applied", shell.Status);

        // Focus is made from the default the first time and hides every pane; the tabs stay.
        await layouts.ApplyCommand.ExecuteAsync("Focus");
        Assert.Empty(WindowLayoutXml.VisibleTools(window.Current));
        Assert.Equal(["a.cs", "b.cs"], WindowLayoutXml.Documents(window.Current));
        Assert.True(layouts.Catalog.Find("Focus")!.IsSaved);

        // Saving under a name that exists asks first, in the dialog.
        await layouts.SaveAsCommand.ExecuteAsync(null);
        Assert.Equal("My layout", dialog.Name);
        dialog.Name = "code_REVIEW";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.IsOpen);
        Assert.Equal("Code_review", dialog.ReplaceName);
        Assert.Equal("Replace", dialog.SaveLabel);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.False(dialog.IsOpen);
        Assert.Equal(["Default", "Debugging", "Focus", "Code_review"], layouts.Catalog.Names);
        window.Current = DefaultLayout;
        await layouts.ApplyCommand.ExecuteAsync("Code_review");
        Assert.Empty(WindowLayoutXml.VisibleTools(window.Current));
        Assert.Equal(["Welcome"], WindowLayoutXml.Documents(window.Current));
    });

    [Fact]
    public Task DebuggingShowsTheDebuggingLayoutAndItsEndBringsBackTheEarlierArrangementWithTheChangesMadeMeanwhile() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var shell = context.Shell;
        var layouts = shell.WindowLayouts;
        // The person's editing arrangement: no tool panes, one tab.
        var editing = WithDocuments(WindowLayoutXml.WithToolsHidden(DefaultLayout), "a.cs");
        var window = new FakeWindow { Current = editing };
        layouts.Attach(window);

        shell.Debugger.IsActive = true;
        await UntilAsync(() => layouts.ActiveRuleLayout == "Debugging", "the Debugging layout");
        Assert.Equal(["Explorer", "Output", "Problems", "Debugger"], WindowLayoutXml.VisibleTools(window.Current));
        Assert.Contains("ContentId=\"Debugger\" IsSelected=\"true\"", window.Current, StringComparison.Ordinal);
        Assert.Equal(["a.cs"], WindowLayoutXml.Documents(window.Current));

        // While debugging, the person picks Output over the Debugger and opens a tab.
        window.Current = WithDocuments(WindowLayoutXml.WithToolSelected(WindowLayoutXml.WithToolSelected(DefaultLayout, "Debugger", 320), "Output", 0), "a.cs", "b.cs");
        shell.Debugger.IsActive = false;
        await UntilAsync(() => layouts.ActiveRuleLayout is null && WindowLayoutXml.VisibleTools(window.Current).Count == 0, "the editing arrangement");
        Assert.Equal(["a.cs", "b.cs"], WindowLayoutXml.Documents(window.Current));

        // That change is the Debugging layout now, on disk too.
        var saved = await new WindowLayoutStore(Path.Combine(shell.DataFolder, "window-layouts")).ReadAsync("Debugging");
        Assert.Contains("ContentId=\"Output\" IsSelected=\"true\"", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("ContentId=\"Debugger\" IsSelected=\"true\"", saved, StringComparison.Ordinal);

        // A rule turned off does not switch.
        layouts.DebuggingLayout = WindowLayoutsViewModel.DontSwitch;
        await UntilAsync(() => layouts.Catalog.Rules.WhileDebugging is null, "the rule to be saved");
        var applied = window.Applied;
        shell.Debugger.IsActive = true;
        await Task.Yield();
        shell.Debugger.IsActive = false;
        await UntilAsync(() => !shell.Debugger.IsActive, "the session to end");
        await Task.Delay(50);
        Assert.Equal(applied, window.Applied);
        Assert.Null(layouts.ActiveRuleLayout);
    });

    [Fact]
    public Task ADeletedLayoutLeavesTheRuleDropdownsAndTheRuleThatNamedItStopsSwitching() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var shell = context.Shell;
        var layouts = shell.WindowLayouts;
        var window = new FakeWindow();
        layouts.Attach(window);
        await layouts.SaveAsCommand.ExecuteAsync(null);
        layouts.Dialog.Name = "Wide";
        await layouts.Dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal(["", "Default", "Debugging", "Focus", "Wide"], layouts.RuleChoices.Select(choice => choice.Value));
        Assert.Equal("(don't switch)", layouts.RuleChoices[0].Label);
        layouts.TestingLayout = "Wide";
        await UntilAsync(() => layouts.Catalog.Rules.WhileTesting == "Wide", "the testing rule to be saved");

        await layouts.ManageCommand.ExecuteAsync(null);
        var dialog = layouts.Dialog;
        Assert.True(dialog.IsOpen && dialog.IsManaging);
        dialog.Selected = dialog.Items.Single(item => item.Name == "Focus");
        Assert.False(dialog.DeleteCommand.CanExecute(null));
        Assert.False(dialog.RenameCommand.CanExecute(null));
        Assert.True(dialog.MoveUpCommand.CanExecute(null));
        dialog.Selected = dialog.Items.Single(item => item.Name == "Wide");
        Assert.False(dialog.MoveDownCommand.CanExecute(null));
        await dialog.MoveUpCommand.ExecuteAsync(null);
        Assert.Equal(["Default", "Debugging", "Wide", "Focus"], dialog.Items.Select(item => item.Name));
        Assert.Equal("Wide", dialog.Selected?.Name);

        await dialog.DeleteCommand.ExecuteAsync(null);
        Assert.True(dialog.IsConfirmingDelete);
        Assert.Contains(dialog.Items, item => item.Name == "Wide");
        await dialog.DeleteCommand.ExecuteAsync(null);
        Assert.DoesNotContain(dialog.Items, item => item.Name == "Wide");
        Assert.Equal("Focus", dialog.Selected?.Name);
        Assert.DoesNotContain(layouts.RuleChoices, choice => choice.Value == "Wide");
        Assert.DoesNotContain(layouts.Layouts, choice => choice.Name == "Wide");
        Assert.Equal(WindowLayoutsViewModel.DontSwitch, layouts.TestingLayout);
        Assert.Equal("Debugging", layouts.DebuggingLayout);
        Assert.Null((await new WindowLayoutStore(Path.Combine(shell.DataFolder, "window-layouts")).LoadAsync()).Rules.WhileTesting);
        dialog.CloseCommand.Execute(null);
        Assert.False(dialog.IsOpen);
    });

    [Fact]
    public Task SaveAsOffersTheLayoutsItCanReplaceAndAPickedOneAsksFirst() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var layouts = context.Shell.WindowLayouts;
        layouts.Attach(new FakeWindow());
        await layouts.SaveAsCommand.ExecuteAsync(null);
        var dialog = layouts.Dialog;
        // Default is the window's own arrangement and cannot be replaced, so it is not offered; the suggestion is a free name.
        Assert.Equal(["Debugging", "Focus"], dialog.NameChoices.Items);
        Assert.Equal("My layout", dialog.NameChoices.Text);
        dialog.NameChoices.Text = "Wide";
        Assert.Equal("Wide", dialog.Name);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.False(dialog.IsOpen);

        await layouts.SaveAsCommand.ExecuteAsync(null);
        Assert.Equal(["Debugging", "Focus", "Wide"], dialog.NameChoices.Items);
        Assert.Equal("My layout", dialog.NameChoices.Text);
        dialog.NameChoices.Text = "Wide";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.IsOpen);
        Assert.Equal("Wide", dialog.ReplaceName);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.False(dialog.IsOpen);
        Assert.Equal(["Default", "Debugging", "Focus", "Wide"], layouts.Catalog.Names);
    });

    [Fact]
    public Task RenamingInTheDialogKeepsTheRuleAndRefusesANameInUse() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var layouts = context.Shell.WindowLayouts;
        layouts.Attach(new FakeWindow());
        foreach (var name in new[] { "Wide", "Tall" })
        {
            await layouts.SaveAsCommand.ExecuteAsync(null);
            layouts.Dialog.Name = name;
            await layouts.Dialog.SaveCommand.ExecuteAsync(null);
        }
        layouts.XamlLayout = "Wide";
        await UntilAsync(() => layouts.Catalog.Rules.WhenXamlActive == "Wide", "the XAML rule to be saved");
        await layouts.ManageCommand.ExecuteAsync(null);
        var dialog = layouts.Dialog;
        dialog.Selected = dialog.Items.Single(item => item.Name == "Wide");
        Assert.Equal("Wide", dialog.NewName);
        dialog.NewName = "tall";
        await dialog.RenameCommand.ExecuteAsync(null);
        Assert.Contains("Tall", dialog.Error, StringComparison.Ordinal);
        dialog.NewName = "Very wide";
        await dialog.RenameCommand.ExecuteAsync(null);
        Assert.Equal("", dialog.Error);
        Assert.Equal("Very wide", dialog.Selected?.Name);
        Assert.Equal("Very wide", layouts.XamlLayout);
        Assert.Equal("Very wide", layouts.Catalog.Rules.WhenXamlActive);
    });

    [Fact]
    public Task RenamingTheLayoutARuleShowsKeepsWhatThePersonArrangedInIt() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var shell = context.Shell;
        var layouts = shell.WindowLayouts;
        var window = new FakeWindow();
        layouts.Attach(window);
        await layouts.SaveAsCommand.ExecuteAsync(null);
        layouts.Dialog.Name = "Wide";
        await layouts.Dialog.SaveCommand.ExecuteAsync(null);
        layouts.DebuggingLayout = "Wide";
        await UntilAsync(() => layouts.Catalog.Rules.WhileDebugging == "Wide", "the debugging rule to be saved");
        shell.Debugger.IsActive = true;
        await UntilAsync(() => layouts.ActiveRuleLayout == "Wide", "the Wide layout");

        // While it shows, the person hides every pane, then renames it.
        window.Current = WindowLayoutXml.WithToolsHidden(DefaultLayout);
        var applied = window.Applied;
        await layouts.ManageCommand.ExecuteAsync(null);
        var dialog = layouts.Dialog;
        dialog.Selected = dialog.Items.Single(item => item.Name == "Wide");
        dialog.NewName = "Very wide";
        await dialog.RenameCommand.ExecuteAsync(null);
        Assert.Equal("Very wide", layouts.ActiveRuleLayout);
        dialog.CloseCommand.Execute(null);

        shell.Debugger.IsActive = false;
        await UntilAsync(() => layouts.ActiveRuleLayout is null, "the session to end");
        Assert.Equal(applied + 1, window.Applied);
        var saved = await new WindowLayoutStore(Path.Combine(shell.DataFolder, "window-layouts")).ReadAsync("Very wide");
        Assert.NotNull(saved);
        Assert.Empty(WindowLayoutXml.VisibleTools(saved));
    });

    [Fact]
    public Task ARuleWhoseLayoutFileIsDamagedStopsTryingAndSaysSoOnce() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var shell = context.Shell;
        var layouts = shell.WindowLayouts;
        var window = new FakeWindow();
        layouts.Attach(window);
        await layouts.SaveAsCommand.ExecuteAsync(null);
        layouts.Dialog.Name = "Wide";
        await layouts.Dialog.SaveCommand.ExecuteAsync(null);
        shell.Debugger.IsActive = true;
        await UntilAsync(() => layouts.ActiveRuleLayout == "Debugging" && !layouts.IsSwitching, "the Debugging layout");
        await File.WriteAllTextAsync(Path.Combine(shell.DataFolder, "window-layouts", "wide.xml"), "not a layout");

        // Every save of the layout being left lists the layouts again; every report of the damage is a status.
        var saves = 0;
        var reports = 0;
        const string Damaged = "That layout's file is damaged. Save the layout again, or delete it under Manage layouts.";
        layouts.Layouts.CollectionChanged += (_, args) =>
        {
            if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) saves++;
        };
        // Cleared after each, so that a report repeated with the same words counts again.
        shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(shell.Status) && shell.Status == Damaged)
            {
                reports++;
                shell.Status = "";
            }
        };
        var applied = window.Applied;
        layouts.DebuggingLayout = "Wide";
        await UntilAsync(() => reports > 0 && !layouts.IsSwitching, "the switch to end");
        Assert.Equal(1, reports);
        Assert.InRange(saves, 1, 3);
        Assert.Equal("Debugging", layouts.ActiveRuleLayout);
        Assert.Equal(applied, window.Applied);

        // Ending the session still brings back the arrangement from before it.
        shell.Debugger.IsActive = false;
        await UntilAsync(() => layouts.ActiveRuleLayout is null && !layouts.IsSwitching, "the session to end");
        Assert.Equal(applied + 1, window.Applied);
        Assert.Equal(1, reports);
    });

    [Fact]
    public Task ThePaletteOpeningAndClosingOverTheDialogKeepsTheNativePreviewSuppressed() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var shell = context.Shell;
        var layouts = shell.WindowLayouts;
        layouts.Attach(new FakeWindow());
        await layouts.SaveAsCommand.ExecuteAsync(null);
        Assert.True(layouts.Dialog.IsOpen);
        Assert.True(shell.Designer.IsOverlayOpen);

        shell.Palette.OpenCommands();
        shell.Palette.CloseCommand.Execute(null);
        Assert.True(shell.Designer.IsOverlayOpen);

        layouts.Dialog.CloseCommand.Execute(null);
        Assert.False(shell.Designer.IsOverlayOpen);
    });
}
