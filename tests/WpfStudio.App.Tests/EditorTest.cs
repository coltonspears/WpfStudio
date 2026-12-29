using System.IO;
using System.Windows;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

/// <summary>An editor in a window of its own, off the screen and without the shell.</summary>
internal static class EditorTest
{
    public static async Task InEditorAsync(string name, string text, Func<EditorSurface, Task> verify, EditorPreferences? preferences = null)
    {
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), name), text);
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new UiDispatcher(Dispatcher.CurrentDispatcher), _ => { }) { Preferences = preferences ?? new(new FontCatalog()) };
        var editor = new EditorSurface { ViewModel = model };
        var window = new Window { Content = editor, Width = 600, Height = 300, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            WpfTest.Settle();
            await verify(editor);
        }
        finally
        {
            window.Close();
        }
    }

    public static async Task UntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++) await Task.Delay(25);
        Assert.True(condition());
    }
}
