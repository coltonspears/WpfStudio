using WpfStudio.App.Controls;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>Waits for the box over the name in the active document, types a new name in it and accepts it, as Enter does.</summary>
    private static async Task RenameInTheCodeAsync(MainWindow window, ShellViewModel shell, string name)
    {
        EditorSurface? editor = null;
        await UntilAsync(() =>
        {
            editor = Descendants<EditorSurface>(window).FirstOrDefault(item => item.IsVisible && ReferenceEquals(item.ViewModel, shell.ActiveDocument));
            return editor?.Renaming.IsAsking == true;
        }, "the box that asks for the new name");
        editor!.Renaming.Text = name;
        editor.Renaming.Accept(review: false);
    }
}
