using WpfStudio.App.Features.XamlToolbox;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.XamlToolbox;

namespace WpfStudio.App.ViewModels;

/// <summary>The shell as the host of Insert control (WPF menu, command palette and the XAML editor's context menu).</summary>
public sealed partial class ShellViewModel : IXamlToolboxHost
{
    private XamlToolboxViewModel? _xamlToolbox;
    // The project controls found for the last index and project, so reopening the palette does not scan the sources again.
    private (WpfIndexSnapshot Index, string Project, string File, IReadOnlyList<XamlToolboxControl> Controls)? _projectControls;

    /// <summary>The palette; made when first asked for, which costs nothing: its lists are built when it opens.</summary>
    public XamlToolboxViewModel XamlToolbox
    {
        get
        {
            if (_xamlToolbox is { } existing) return existing;
            var palette = _xamlToolbox = new XamlToolboxViewModel(this);
            XamlToolboxRequests.Register(palette, editor =>
            {
                if (!Documents.Contains(editor)) return false;
                palette.OpenOnAsync(editor).Forget(ReportBackgroundFault);
                return true;
            });
            // Another overlay closing recomputes the designer's suppression without this one; it stays while the palette is open.
            Designer.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Designer.IsOverlayOpen) && palette.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
            };
            return palette;
        }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task InsertControlAsync() => XamlToolbox.OpenAsync();

    private IReadOnlyList<XamlToolboxScaffoldChoice>? _scaffoldChoices;
    /// <summary>
    /// The templates New WPF item lists, for the project it creates in: Behavior is unavailable, with the reason, when that
    /// project does not reference Microsoft.Xaml.Behaviors.Wpf. Read when the form is first built, and again each time it opens.
    /// </summary>
    public IReadOnlyList<XamlToolboxScaffoldChoice> XamlToolboxScaffoldChoices
    {
        get
        {
            if (_scaffoldChoices is { } choices) return choices;
            PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(IsScaffoldOpen) || !IsScaffoldOpen) return;
                _scaffoldChoices = ScaffoldChoices();
                OnPropertyChanged(nameof(XamlToolboxScaffoldChoices));
            };
            return _scaffoldChoices = ScaffoldChoices();
        }
    }

    private IReadOnlyList<XamlToolboxScaffoldChoice> ScaffoldChoices()
    {
        // The same project the files are created in (see CreateWpfItemAsync).
        var target = Projects.FirstOrDefault(p => p.ProjectPath == Explorer.SelectedNode?.ProjectPath) ?? StartupProject;
        bool? behaviors = target?.Dependencies is { } dependencies
            ? dependencies.Any(d => d.Kind == "Package" && d.Name.Equals(ScaffoldingService.BehaviorsPackage, StringComparison.OrdinalIgnoreCase)) : null;
        var choices = WpfStudio.Core.Wpf.XamlToolbox.XamlToolboxScaffoldChoices.For(behaviors);
        if (choices.FirstOrDefault(choice => choice.Kind == SelectedScaffoldKind) is { IsAvailable: false }) SelectedScaffoldKind = ScaffoldKind.ViewAndViewModel;
        return choices;
    }

    EditorViewModel? IXamlToolboxHost.ActiveEditor => ActiveDocument;
    bool IXamlToolboxHost.ShowsDocument(EditorViewModel editor) => Documents.Contains(editor);
    void IXamlToolboxHost.Activate(EditorViewModel editor) { if (!ReferenceEquals(ActiveDocument, editor)) ActiveDocument = editor; }
    string IXamlToolboxHost.DataDirectory => _paths.DataDirectory;
    void IXamlToolboxHost.ShowStatus(string status) => Status = status;
    void IXamlToolboxHost.ReportFault(Exception fault) => ReportBackgroundFault(fault);
    void IXamlToolboxHost.OverlayChanged()
    {
        UpdateDesignerOverlay();
        if (_xamlToolbox?.IsOpen == true) Designer.IsOverlayOpen = true;
    }

    IReadOnlyList<XamlToolboxControl> IXamlToolboxHost.ProjectControls(EditorViewModel editor)
    {
        var path = editor.State.Path;
        return ProjectControlsOf(path, editor.XamlProject ?? Projects.FirstOrDefault(p => p.Files.Any(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase))));
    }

    private IReadOnlyList<XamlToolboxControl> ProjectControlsOf(string path, WpfStudio.Contracts.WorkspaceProject? project)
    {
        if (WpfExplorer.Index is not { } index || project is null) return [];
        if (_projectControls is { } cached && ReferenceEquals(cached.Index, index) && cached.Project == project.ProjectPath && cached.File == path) return cached.Controls;
        var files = project.Files.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A view cannot contain itself, so the file's own class and its code-behind are left out.
        var controls = XamlToolboxSearch.ProjectControls(index.Items, index.Texts, file => files.Contains(file)
            && !file.Equals(path, StringComparison.OrdinalIgnoreCase) && !file.Equals(path + ".cs", StringComparison.OrdinalIgnoreCase));
        _projectControls = (index, project.ProjectPath, path, controls);
        return controls;
    }
}
