using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>What an entry of the Tests pane's Playlist list does.</summary>
public enum TestPlaylistChoiceKind { All, Playlist, Open }

/// <summary>An entry of the Tests pane's Playlist list: every test, one playlist file, or the way to open another one.</summary>
public sealed class TestPlaylistChoice
{
    public static TestPlaylistChoice All { get; } = new(TestPlaylistChoiceKind.All, null, "All tests", "Every test of the solution");
    public static TestPlaylistChoice Open { get; } = new(TestPlaylistChoiceKind.Open, null, "Open a playlist file…", "A .playlist file from anywhere, such as one Visual Studio's Test Explorer saved");

    internal TestPlaylistChoice(TestPlaylistChoiceKind kind, string? path, string label, string detail)
    {
        Kind = kind;
        Path = path;
        Label = label;
        Detail = detail;
    }

    public TestPlaylistChoiceKind Kind { get; }
    /// <summary>The playlist file; null for every test and for opening one.</summary>
    public string? Path { get; }
    public string Label { get; }
    /// <summary>Where the file is, for its tooltip.</summary>
    public string Detail { get; }
    public override string ToString() => Label;
}

/// <summary>An entry of the tree's Add to playlist menu: a playlist, or New playlist… last.</summary>
/// <param name="Path">The playlist the selected tests go into; null for a new one.</param>
public sealed record TestPlaylistMenuEntry(string Label, ICommand Command, string? Path);

/// <summary>
/// The small form New playlist… shows over the tests: a name, checked as it is typed against what Windows does not take in a file name and
/// the playlists there are, for a file saved beside the solution.
/// </summary>
public sealed partial class TestPlaylistFormViewModel : ObservableObject
{
    private readonly IReadOnlyList<string> _taken;
    private readonly Func<TestPlaylistFormViewModel, Task> _create;
    private readonly Action _close;

    internal TestPlaylistFormViewModel(IReadOnlyList<string> tests, string folder, IReadOnlyList<string> taken, Func<TestPlaylistFormViewModel, Task> create, Action close)
    {
        Tests = tests;
        Folder = folder;
        _taken = taken;
        _create = create;
        _close = close;
        Problem = TestPlaylistFile.NameProblem("", taken);
    }

    /// <summary>The full names of the tests the new playlist starts with.</summary>
    public IReadOnlyList<string> Tests { get; }
    /// <summary>The solution's folder, where the file is saved.</summary>
    public string Folder { get; }

    public string Summary => Tests.Count switch
    {
        0 => "It starts empty. Add tests to it from the list's context menu.",
        1 => $"It starts with {Tests[0]}.",
        _ => $"It starts with the {Tests.Count:N0} tests you selected.",
    };

    public string Where => $"Saved as <name>.playlist in {Folder}, beside the solution, where Visual Studio's Test Explorer can open it too.";

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    partial void OnNameChanged(string value) => Problem = TestPlaylistFile.NameProblem(value, _taken);

    /// <summary>Why the name cannot be used; null when it can.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial bool IsSaving { get; private set; }

    /// <summary>Saving failed, as when a file of that name appeared meanwhile.</summary>
    internal void Fail(string problem) => Problem = problem;

    private bool CanCreate() => Problem is null && !IsSaving;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateAsync()
    {
        IsSaving = true;
        try
        {
            await _create(this);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _close();
}
