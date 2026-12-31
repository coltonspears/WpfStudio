using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Shell;
using System.Windows.Threading;

namespace WpfStudio.App.Services;

/// <summary>Lists the solutions opened last in the menu of the application's taskbar button and its entry in the Start menu.</summary>
internal static class RecentSolutionsJumpList
{
    public static void Attach(Application application, ObservableCollection<string> recent)
    {
        // Run as "dotnet WpfStudio.dll", the entries would start dotnet.
        if (Environment.ProcessPath is not { } program || Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return;
        DispatcherOperation? pending = null;
        recent.CollectionChanged += (_, _) => UpdateSoon();
        UpdateSoon();

        // Opening a solution takes it out of the list and puts it first, so the list is written once both are done.
        void UpdateSoon()
        {
            pending?.Abort();
            pending = application.Dispatcher.InvokeAsync(() => JumpList.SetJumpList(application, Create(program, recent)), DispatcherPriority.ApplicationIdle);
        }
    }

    internal static JumpList Create(string program, IEnumerable<string> recent) => new([.. recent.Select(path => new JumpTask
    {
        Title = Path.GetFileNameWithoutExtension(path),
        Description = path,
        CustomCategory = "Recent solutions",
        ApplicationPath = program,
        IconResourcePath = program,
        Arguments = $"\"{path}\"",
    })], showFrequent: false, showRecent: false);
}
