using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.XamlToolbox;

namespace WpfStudio.App.Features.XamlToolbox;

/// <summary>What Insert control needs from the shell.</summary>
public interface IXamlToolboxHost
{
    EditorViewModel? ActiveEditor { get; }
    /// <summary>Whether <paramref name="editor"/> is one of this shell's open documents.</summary>
    bool ShowsDocument(EditorViewModel editor);
    void Activate(EditorViewModel editor);
    string DataDirectory { get; }
    /// <summary>The controls the project of <paramref name="editor"/> declares, from the WPF index; empty before it is built.</summary>
    IReadOnlyList<XamlToolboxControl> ProjectControls(EditorViewModel editor);
    void ShowStatus(string status);
    void OverlayChanged();
    void ReportFault(Exception fault);
}

/// <summary>A row of the palette.</summary>
public sealed record XamlToolboxRow(XamlToolboxControl Control, string Group)
{
    public string Title => Control.Title;
    public string Description => Control.Description;
    public string Category => Control.CategoryLabel;

    public string Icon => Control.Category switch
    {
        XamlToolboxCategory.Layout => "Grid", XamlToolboxCategory.Input => "Input", XamlToolboxCategory.Data => "List", XamlToolboxCategory.TextAndMedia => "Text",
        XamlToolboxCategory.Menus => "More", XamlToolboxCategory.Shapes => "Shape", XamlToolboxCategory.ThisProject => "Markup", _ => "Layers"
    };
}

/// <summary>
/// Insert control: a searchable list of controls and patterns, grouped by category with the recently used first, that writes
/// the chosen one at the caret of a XAML editor as a snippet. Opened on the editor in front; nothing is prepared before that.
/// </summary>
public sealed partial class XamlToolboxViewModel(IXamlToolboxHost host) : ObservableObject
{
    private EditorViewModel? _editor;
    private XamlToolboxRecent? _recent;
    private IReadOnlyList<XamlToolboxControl> _controls = [];
    private CancellationTokenSource? _probe;
    private XamlToolboxBindings _bindings = XamlToolboxBindings.None;
    private XamlToolboxCaretContext? _context;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value) => host.OverlayChanged();

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    partial void OnQueryChanged(string value) => Filter();

    [ObservableProperty]
    public partial IReadOnlyList<XamlToolboxRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InsertCommand))]
    public partial XamlToolboxRow? Selected { get; set; }

    partial void OnSelectedChanged(XamlToolboxRow? value) => OnPropertyChanged(nameof(Preview));

    /// <summary>Where the bindings come from, or that they are placeholders.</summary>
    [ObservableProperty]
    public partial string BindingNote { get; private set; } = "";

    /// <summary>A note about the place the element goes, such as a parent that already has its one child; empty when there is none.</summary>
    [ObservableProperty]
    public partial string PlaceNote { get; private set; } = "";

    public bool HasPlaceNote => PlaceNote.Length > 0;
    partial void OnPlaceNoteChanged(string value) => OnPropertyChanged(nameof(HasPlaceNote));

    /// <summary>The XAML the selected entry inserts, with the bindings known so far.</summary>
    public string Preview => Selected is { } row ? XamlToolboxCatalog.Preview(Render(row.Control, Prefix(row.Control)?.Prefix)) : "";

    /// <summary>Opens on the XAML editor in front, unless its caret is where no element can go; the status bar then says why.</summary>
    [RelayCommand]
    public Task OpenAsync() => OpenOnAsync(host.ActiveEditor);

    /// <summary>Opens on <paramref name="editor"/>, as its context menu asks.</summary>
    public async Task OpenOnAsync(EditorViewModel? editor)
    {
        if (editor is null || !editor.IsXaml)
        {
            host.ShowStatus("Open a XAML file to insert a control");
            return;
        }
        if (editor.IsReadOnly)
        {
            host.ShowStatus("This file is read-only");
            return;
        }
        var caret = Math.Clamp(editor.State.CaretOffset, 0, editor.State.Content.Length);
        var context = XamlToolboxCaret.Classify(editor.State.Content, caret);
        if (context.Problem is { } problem)
        {
            host.ShowStatus(problem);
            return;
        }
        _editor = editor;
        _context = context;
        _controls = [.. XamlToolboxCatalog.All, .. host.ProjectControls(editor)];
        _bindings = XamlToolboxBindings.None;
        BindingNote = "Looking for the view model's properties…";
        PlaceNote = context.OneChildWarning ?? "";
        Query = "";
        Filter();
        IsOpen = true;
        if (_recent is null)
        {
            var recent = new XamlToolboxRecent(Path.Combine(host.DataDirectory, "xaml-toolbox-recent.json"));
            await recent.LoadAsync();
            _recent = recent;
            if (IsOpen && Query.Length == 0) Filter();
        }
        ProbeBindingsAsync(editor, caret).Forget(host.ReportFault);
    }

    private async Task ProbeBindingsAsync(EditorViewModel editor, int caret)
    {
        _probe?.Cancel();
        _probe?.Dispose();
        var probe = _probe = new CancellationTokenSource();
        XamlToolboxBindings bindings;
        try
        {
            bindings = await editor.XamlToolboxBindingsAsync(caret, probe.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception) when (!probe.IsCancellationRequested)
        {
            bindings = XamlToolboxBindings.None;
        } // Placeholders are the answer when the worker cannot help.
        // A later opening, or a closed palette, makes this answer stale.
        if (probe.IsCancellationRequested || !ReferenceEquals(_probe, probe) || !ReferenceEquals(editor, _editor)) return;
        _bindings = bindings;
        BindingNote = bindings.ViewModel is { } type ? $"Bindings use the properties of {type}." : "The view model is not known here: bindings are placeholders to type over.";
        OnPropertyChanged(nameof(Preview));
    }

    private void Filter()
    {
        Rows = [.. XamlToolboxSearch.Rank(_controls, Query, _recent?.Ids ?? []).Select(match => new XamlToolboxRow(match.Control, match.Group))];
        Selected = Rows.Count > 0 ? Rows[0] : null;
    }

    [RelayCommand]
    private void Next() => Move(1);

    [RelayCommand]
    private void Previous() => Move(-1);

    private void Move(int step)
    {
        if (Rows.Count == 0) return;
        var index = Selected is null ? -1 : IndexOf(Selected);
        Selected = Rows[Math.Clamp(index + step, 0, Rows.Count - 1)];
    }

    private int IndexOf(XamlToolboxRow row)
    {
        for (var i = 0; i < Rows.Count; i++) if (ReferenceEquals(Rows[i], row)) return i;
        return -1;
    }

    [RelayCommand]
    public void Close()
    {
        _probe?.Cancel();
        IsOpen = false;
        _editor = null;
    }

    private bool CanInsert() => Selected is not null;

    /// <summary>
    /// Writes the selected entry at the caret. The caret is read again, because the document may have changed behind the palette;
    /// a caret that has moved into a tag inserts nothing.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanInsert))]
    private async Task InsertAsync()
    {
        if (Selected is not { } row || _editor is not { } editor) return;
        Close();
        if (!host.ShowsDocument(editor) || editor.IsReadOnly)
        {
            host.ShowStatus("The file closed before the control was inserted");
            return;
        }
        host.Activate(editor);
        var text = editor.State.Content;
        var caret = Math.Clamp(editor.State.CaretOffset, 0, text.Length);
        var context = XamlToolboxCaret.Classify(text, caret);
        if (context.Problem is { } problem)
        {
            host.ShowStatus(problem);
            return;
        }
        var declaration = Prefix(row.Control, text);
        if (row.Control.ClrNamespace is not null && declaration is null)
        {
            host.ShowStatus("This file has no root element to declare the control's namespace on");
            return;
        }
        _context = context;
        var plan = XamlToolboxInsertion.Plan(text, caret, Render(row.Control, declaration?.Prefix));
        editor.InsertXamlToolbox(plan, declaration);
        host.ShowStatus(context.OneChildWarning ?? (declaration is { AddsDeclaration: true } ? $"Inserted {row.Title} and declared xmlns:{declaration.Prefix}." : $"Inserted {row.Title}. Tab moves between its values; Enter finishes."));
        if (_recent is { } recent)
        {
            try
            {
                await recent.UseAsync(row.Control.Id);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // The list is a convenience; a failed write loses only its order.
        }
    }

    private string Render(XamlToolboxControl control, string? prefix) => XamlToolboxCatalog.Render(control, _bindings, _context?.Parent?.Split('.')[0], prefix);

    /// <summary>The prefix a project control is written with in the editor's text, and the declaration it needs; null for built-in entries.</summary>
    private XamlToolboxNamespaceEdit? Prefix(XamlToolboxControl control, string? text = null) =>
        control.ClrNamespace is { } ns && (text ?? _editor?.State.Content) is { } document ? XamlToolboxNamespaces.Map(document, ns) : null;
}

/// <summary>
/// Routes the editor context menu's "Insert control…" to the shell that shows the editor. Each shell registers a function
/// that opens its palette when the editor is one of its documents. The table holds shells weakly, so one that is gone (as in
/// tests that make many) is not kept alive by it.
/// </summary>
public static class XamlToolboxRequests
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<XamlToolboxViewModel, Func<EditorViewModel, bool>> Routes = new();

    /// <summary><paramref name="tryOpen"/> opens <paramref name="palette"/> on an editor of its shell and returns true, or returns false.</summary>
    internal static void Register(XamlToolboxViewModel palette, Func<EditorViewModel, bool> tryOpen) => Routes.AddOrUpdate(palette, tryOpen);

    internal static void Request(EditorViewModel editor)
    {
        foreach (var (_, tryOpen) in Routes)
            if (tryOpen(editor)) return;
    }
}
