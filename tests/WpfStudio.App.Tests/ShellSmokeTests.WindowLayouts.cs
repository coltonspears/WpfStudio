using System.IO;
using System.Windows;
using System.Windows.Controls;
using AvalonDock;
using AvalonDock.Layout;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>
    /// Named layouts in the real window: a layout saved under a name brings its panes back, Focus hides them all, debugging
    /// shows the Debugging layout and its end brings back the earlier arrangement. The open tabs, the active editor and the
    /// panes' views stay the same throughout.
    /// </summary>
    private static async Task VerifyWindowLayoutsAsync(string data, DockingManager manager, ShellViewModel shell)
    {
        var layouts = shell.WindowLayouts;
        LayoutAnchorable Tool(string id) => manager.Layout.Descendents().OfType<LayoutAnchorable>().Single(tool => tool.ContentId == id);
        bool Shown(string id) => manager.Layout.Descendents().OfType<LayoutAnchorable>().Any(tool => tool.ContentId == id && tool.IsVisible);
        object[] Tabs() => [.. manager.Layout.Descendents().OfType<LayoutDocument>().Select(document => document.Content)];
        async Task UntilAsync(Func<bool> condition, string what)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!condition())
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Still waiting for " + what);
                await Task.Delay(20);
            }
            await Idle();
        }
        var tabs = Tabs();
        var editor = shell.ActiveDocument;
        Assert.NotNull(editor);
        shell.ShowToolCommand.Execute("Problems");
        await Idle();
        var problems = Tool("Problems").Content;
        var problemsView = Descendants<UserControl>((DependencyObject)problems).First();
        manager.ActiveContent = editor;
        await Idle();

        // Save as, with WPF Explorer hidden.
        Tool("WpfTools").Hide();
        await Idle();
        await layouts.SaveAsCommand.ExecuteAsync(null);
        await Idle();
        Assert.True(layouts.Dialog.IsOpen);
        layouts.Dialog.Name = "Smoke layout";
        await layouts.Dialog.SaveCommand.ExecuteAsync(null);
        await Idle();
        Assert.False(layouts.Dialog.IsOpen);
        Assert.True(File.Exists(Path.Combine(data, "window-layouts", "smoke-layout.xml")));

        // Focus: every tool pane hidden, the tabs and the editor as they were.
        shell.ShowToolCommand.Execute("WpfTools");
        await Idle();
        manager.ActiveContent = editor;
        await Idle();
        await layouts.ApplyCommand.ExecuteAsync("Focus");
        await Idle();
        Assert.DoesNotContain(manager.Layout.Descendents().OfType<LayoutAnchorable>(), tool => tool.IsVisible);
        Assert.Equal(tabs, Tabs());
        Assert.Same(editor, shell.ActiveDocument);
        Assert.Same(editor, manager.ActiveContent);

        // The saved layout: WPF Explorer stays hidden, the rest return with the same views.
        await layouts.ApplyCommand.ExecuteAsync("Smoke layout");
        await Idle();
        Assert.True(Shown("Explorer"));
        Assert.True(Shown("Problems"));
        Assert.False(Shown("WpfTools"));
        Assert.Equal(tabs, Tabs());
        Assert.Same(problems, Tool("Problems").Content);
        shell.ShowToolCommand.Execute("Problems");
        await Idle();
        Assert.Same(problemsView, Descendants<UserControl>((DependencyObject)problems).First());
        Assert.Same(shell, problemsView.DataContext);
        shell.ShowToolCommand.Execute("WpfTools");
        await Idle();
        Assert.True(Shown("WpfTools"));
        manager.ActiveContent = editor;
        await Idle();

        // Debugging: its layout while the session lasts, then the arrangement from before it, and the change made meanwhile kept.
        Tool("Output").Hide();
        await Idle();
        shell.Debugger.IsActive = true;
        await UntilAsync(() => layouts.ActiveRuleLayout == "Debugging", "the Debugging layout");
        Assert.True(Shown("Debugger") && Tool("Debugger").IsSelected);
        Assert.True(Shown("Output"));
        Assert.Equal(tabs, Tabs());
        Tool("Problems").IsSelected = true;
        await Idle();
        shell.Debugger.IsActive = false;
        await UntilAsync(() => layouts.ActiveRuleLayout is null, "the editing arrangement");
        Assert.False(Shown("Output"));
        Assert.True(Shown("WpfTools"));
        Assert.Equal(tabs, Tabs());
        Assert.Same(editor, shell.ActiveDocument);
        Assert.Contains("ContentId=\"Problems\" IsSelected=\"true\"", await File.ReadAllTextAsync(Path.Combine(data, "window-layouts", "debugging.xml")), StringComparison.Ordinal);
        shell.ShowToolCommand.Execute("Output");
        await Idle();
    }
}
