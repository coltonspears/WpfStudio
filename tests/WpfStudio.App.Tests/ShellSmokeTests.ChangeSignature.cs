using System.IO;
using System.Windows;
using System.Windows.Controls;
using WpfStudio.App.ViewModels;
using WpfStudio.App.Views.Shell;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>Builds the change signature overlay for a described method, adds a parameter and closes it again; the worker is not asked.</summary>
    private static async Task VerifyChangeSignatureOverlayAsync(string root, MainWindow window, ShellViewModel shell)
    {
        var form = shell.ChangeSignatureForm;
        form.Open(null!, new(Path.Combine(root, "samples/CounterApp/CounterViewModel.cs"), 0, 1), "", new(1, "Method", "Save", "public void Save", "(", ")",
            [new("id", "int", "", null, false, false), new("name", "string", "", "\"\"", false, false)], 2, 1, [], ["int", "string"]));
        await Idle();
        var overlay = Descendants<ChangeSignatureOverlay>(window).Single();
        Assert.True(overlay.IsVisible);
        var list = Descendants<ListBox>(overlay).Single();
        Assert.Equal(2, list.Items.Count);
        form.NewType = "bool";
        form.NewName = "force";
        form.NewDefault = "false";
        form.AddParameterCommand.Execute(null);
        await Idle();
        Assert.Equal(3, list.Items.Count);
        Assert.Equal("public void Save(int id, string name = \"\", bool force = false)", form.Preview);
        Screenshot((FrameworkElement)window.Content, Path.Combine(root, "artifacts/screenshots/change-signature.png"));
        form.CancelCommand.Execute(null);
        await Idle();
        Assert.False(overlay.IsVisible);
    }
}
