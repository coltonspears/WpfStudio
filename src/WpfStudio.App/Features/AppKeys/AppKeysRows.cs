using System.IO;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Workspace.AppKeys;

namespace WpfStudio.App.Features.AppKeys;

/// <summary>What the keyboard map needs from the shell, besides the workbench's facts and navigation.</summary>
public interface IAppKeysHost : IWorkbenchHost
{
    IUiDispatcher UiDispatcher { get; }
    /// <summary>The loaded projects, with their files.</summary>
    IReadOnlyList<WorkspaceProject> LoadedProjects { get; }
    /// <summary>Puts text on the clipboard; false when another program holds it.</summary>
    bool CopyText(string text);
}

/// <summary>An entry of the overlay's dropdowns: what it shows, and the project file or window it stands for; null for all of them.</summary>
public sealed record AppKeysChoice(string Display, string? Key);

/// <summary>A row of the map's table: a key, what it does, where it is written and where it works, with its problems.</summary>
public sealed record AppKeysTableRow(AppKeysBinding Binding, string Kind, string Location, string Problem, string Severity)
{
    public string Gesture => Binding.GestureText;
    public string Does => Binding.Command;
    public string Scope => Binding.Scope;
    public bool HasProblem => Problem.Length > 0;

    /// <summary>"key binding", "access key": the row's kind in a few words.</summary>
    public static string KindText(AppKeysKind kind) => kind switch
    {
        AppKeysKind.KeyBinding => "key binding",
        AppKeysKind.MouseBinding => "mouse binding",
        AppKeysKind.CommandGesture => "command",
        AppKeysKind.BuiltIn => "WPF command",
        AppKeysKind.MenuText => "menu text",
        _ => "access key",
    };

    /// <summary>"MainWindow.xaml:12".</summary>
    public static string LocationOf(string path, int line) => $"{Path.GetFileName(path)}:{line}";
}

/// <summary>A problem of the map's findings list.</summary>
public sealed record AppKeysFindingRow(AppKeysFinding Finding, string Location)
{
    public string Id => Finding.Id;
    public string Severity => Finding.Severity;
    public string Message => Finding.Message;
    public string Hint => Finding.Hint;
}
