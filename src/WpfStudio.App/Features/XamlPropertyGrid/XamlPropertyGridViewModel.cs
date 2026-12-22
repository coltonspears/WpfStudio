using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.XamlPropertyGrid;

namespace WpfStudio.App.Features.XamlPropertyGrid;

/// <summary>What the element property editor needs from the shell.</summary>
public interface IXamlPropertyGridHost
{
    /// <summary>The editor F4 means: the active one, or the one last used before a tool pane took the focus.</summary>
    EditorViewModel? XamlPropertyGridEditor { get; }
    bool IsOpenDocument(EditorViewModel editor);
    /// <summary>The solution's WPF index, for the brush and colour resources; null before it is built.</summary>
    WpfIndexSnapshot? WpfIndex { get; }
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed, so the designer's native preview can step aside.</summary>
    void XamlPropertyGridOverlayChanged();
    void ReportFault(Exception fault);
}

/// <summary>
/// Element properties (F4): the properties of the XAML element at the caret, each with an editor that fits its type, written to the document
/// the moment a valid value is chosen, one undo step each. Parent, Previous and Next move to another element without closing.
/// </summary>
public sealed partial class XamlPropertyGridViewModel(IXamlPropertyGridHost host, XamlPropertyGridSchema schema, FontCatalog fonts) : ObservableObject
{
    private EditorViewModel? _editor;
    private IReadOnlyList<XamlPropertyGridPropertyType> _properties = [];
    private IReadOnlyList<XamlPropertyGridRowViewModel> _rows = [];
    private CancellationTokenSource? _load;
    private int _generation;

    public FontCatalog Fonts { get; } = fonts;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value) => host.XamlPropertyGridOverlayChanged();

    /// <summary>The element shown, as it was read from the document; every write checks the document still has it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyCanExecuteChangedFor(nameof(GoToParentCommand), nameof(GoToPreviousCommand), nameof(GoToNextCommand))]
    public partial XamlPropertyGridElement? Element { get; private set; }

    public string Title => Element?.Title ?? "";

    /// <summary>Where the property list came from, or why it is short.</summary>
    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    /// <summary>The last refusal or problem; empty when all is well.</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    partial void OnSearchChanged(string value) => ApplySearch();

    /// <summary>Group headings and rows, in order, for one virtualised list.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<object> Items { get; private set; } = [];

    public IReadOnlyList<XamlPropertyGridRowViewModel> Rows => _rows;

    /// <summary>Opens on the element at the caret of the current XAML editor; says in the status bar why when there is none.</summary>
    public async Task OpenAsync()
    {
        var editor = host.XamlPropertyGridEditor;
        if (editor is null || !editor.IsXaml)
        {
            host.ShowStatus("Element properties: open a XAML file and put the caret in an element.");
            return;
        }
        if (editor.IsReadOnly)
        {
            host.ShowStatus("Element properties: this file is read-only.");
            return;
        }
        var text = editor.State.Content;
        var caret = editor.State.CaretOffset;
        var read = await Task.Run(() => XamlPropertyGridReader.ReadAt(text, caret));
        if (read.Element is null)
        {
            host.ShowStatus("Element properties: " + read.Error);
            return;
        }
        _editor = editor;
        Search = "";
        IsOpen = true;
        FollowFonts();
        await ShowAsync(read.Element, text, "");
    }

    private bool _followingFonts;

    /// <summary>Font rows offer the installed families, which fill in from a background thread the first time they are read; once, since the grid lives as long as the shell.</summary>
    private void FollowFonts()
    {
        if (_followingFonts) return;
        _followingFonts = true;
        Fonts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FontCatalog.Families)) foreach (var row in _rows) row.FontsChanged();
        };
    }

    [RelayCommand]
    private void Close()
    {
        if (!IsOpen) return;
        _load?.Cancel();
        _generation++;
        IsOpen = false;
        Items = [];
        _rows = [];
        Element = null;
        Message = "";
        // Back to the editor, its caret on the element last shown.
        if (_editor is { } editor && host.IsOpenDocument(editor)) editor.Navigate(editor.State.CaretOffset);
        _editor = null;
    }

    [RelayCommand(CanExecute = nameof(CanGoToParent))]
    private Task GoToParentAsync() => MoveAsync(Element?.Parent?.Start);

    private bool CanGoToParent() => Element?.Parent is not null;

    [RelayCommand(CanExecute = nameof(CanGoToPrevious))]
    private Task GoToPreviousAsync() => MoveAsync(Element?.PreviousStart);

    private bool CanGoToPrevious() => Element?.PreviousStart is not null;

    [RelayCommand(CanExecute = nameof(CanGoToNext))]
    private Task GoToNextAsync() => MoveAsync(Element?.NextStart);

    private bool CanGoToNext() => Element?.NextStart is not null;

    /// <summary>Shows another element and puts the editor's caret on its name, without taking the focus from this overlay.</summary>
    private async Task MoveAsync(int? start)
    {
        if (start is not { } target || _editor is not { } editor || Element is not { } element) return;
        if (!host.IsOpenDocument(editor))
        {
            Message = "The file was closed.";
            return;
        }
        var text = editor.State.Content;
        if (!IsCurrent(text, element))
        {
            await ReReadAsync(text, element);
            return;
        }
        var read = XamlPropertyGridReader.ReadElement(text, target);
        if (read.Element is null)
        {
            Message = read.Error ?? XamlPropertyGridEdits.GoneMessage;
            return;
        }
        var caret = target + 1;
        editor.RestoreSelection(caret, caret, 0);
        await ShowAsync(read.Element, text, "");
    }

    /// <summary>Closes and puts the caret on the element that sets a property with element syntax, to edit it there.</summary>
    internal void GoToElement(int start)
    {
        var editor = _editor;
        Close();
        if (editor is not null && host.IsOpenDocument(editor)) editor.Navigate(start + 1);
    }

    /// <summary>
    /// Writes one property (null removes the attribute) as one undo step. False, with <see cref="Message"/> saying why, when nothing was
    /// written: the value is refused, the file closed, or the element changed underneath, in which case it is read again.
    /// </summary>
    internal bool Write(XamlPropertyGridRowViewModel row, string? value)
    {
        if (_editor is not { } editor || Element is not { } element) return false;
        if (!host.IsOpenDocument(editor))
        {
            Message = "The file was closed, so nothing was written.";
            return false;
        }
        var text = editor.State.Content;
        var plan = XamlPropertyGridEdits.Plan(text, element, row.Name, value);
        if (plan.Error is { } error)
        {
            if (plan.IsStale && plan.Element is { } again) ShowAsync(again, text, error).Forget(host.ReportFault);
            else if (plan.IsStale) Message = error;
            else row.Error = error;
            return false;
        }
        if (plan.Edit is { } edit)
        {
            editor.ApplySteps([[new TextReplacement(edit.Start, edit.Length, edit.NewText)]]);
            if (editor.State.Content != WorkspaceEditTransaction.ApplyTextEdits(text, [edit]))
            {
                // The editor took the text differently (it changed meanwhile): show what is there now.
                ReReadAsync(editor.State.Content, element).Forget(host.ReportFault);
                return false;
            }
        }
        Message = "";
        Element = plan.Element;
        if (plan.Element is { } updated)
        {
            var infos = XamlPropertyGridCatalog.Rows(updated, _properties).ToDictionary(info => info.Name, StringComparer.Ordinal);
            foreach (var shown in _rows)
                if (infos.TryGetValue(shown.Name, out var info)) shown.Update(info);
        }
        return true;
    }

    private static bool IsCurrent(string text, XamlPropertyGridElement element)
        => XamlPropertyGridReader.ReadElement(text, element.Start).Element?.StartTag == element.StartTag;

    private Task ReReadAsync(string text, XamlPropertyGridElement element)
    {
        var again = XamlPropertyGridReader.Relocate(text, element);
        if (again is null)
        {
            Message = XamlPropertyGridEdits.GoneMessage;
            return Task.CompletedTask;
        }
        return ShowAsync(again, text, XamlPropertyGridEdits.StaleMessage);
    }

    /// <summary>Reads the element's properties (WPF's by reflection, the project's from the language worker) and builds the rows.</summary>
    private async Task ShowAsync(XamlPropertyGridElement element, string text, string message)
    {
        _load?.Cancel();
        var load = _load = new CancellationTokenSource();
        var generation = ++_generation;
        var editor = _editor;
        Element = element;
        Message = message;
        IsLoading = true;
        try
        {
            var wpf = element.IsPresentation ? await Task.Run(() => schema.PropertiesOf(element.LocalName), load.Token) : null;
            IReadOnlyList<XamlPropertyGridPropertyType> properties = wpf ?? (editor is null ? [] : await ProjectPropertiesAsync(editor, text, element, load.Token));
            if (generation != _generation) return;
            Detail = wpf is not null ? $"{element.LocalName}, a WPF element. Properties it sets come first."
                : properties.Count > 0 ? "Properties from the project's types"
                : "Only the attributes it sets are listed: the language worker does not know this type yet. Build the project, then open Element properties again.";
            _properties = properties;
            var index = host.WpfIndex;
            IReadOnlyList<string>? brushes = null, colours = null;
            _rows = [.. XamlPropertyGridCatalog.Rows(element, properties).Select(info => new XamlPropertyGridRowViewModel(this, info, info.Editor.Kind switch
            {
                XamlPropertyGridEditorKind.Brush => brushes ??= ResourceKeys(index, editor?.State.Path, kind => kind.EndsWith("Brush", StringComparison.Ordinal)),
                XamlPropertyGridEditorKind.Color => colours ??= ResourceKeys(index, editor?.State.Path, kind => kind == "Color"),
                _ => [],
            }) { Section = info.IsSet ? XamlPropertyGridCatalog.SetGroup : info.Group })];
            ApplySearch();
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        finally
        {
            if (generation == _generation) IsLoading = false;
        }
    }

    /// <summary>The properties XAML completion offers for a type of the project, with the types it describes them by.</summary>
    private async Task<IReadOnlyList<XamlPropertyGridPropertyType>> ProjectPropertiesAsync(EditorViewModel editor, string text, XamlPropertyGridElement element, CancellationToken token)
    {
        if (XamlPropertyGridReader.MemberQuery(text, element) is not { } query) return [];
        IReadOnlyList<CompletionEntry> entries;
        try
        {
            entries = await editor.XamlPropertyGridMembersAsync(query.Text, query.Position, token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Message = "The language worker could not list the properties: " + exception.Message;
            return [];
        }
        return await Task.Run(() => entries
            .Where(entry => entry.Tags.Contains("Property") && !entry.DisplayText.Contains(':') && !entry.DisplayText.Contains('.'))
            .Select(entry => entry.Description?.Split(' ', 2)[0] is { Length: > 0 } type ? schema.Resolve(entry.DisplayText, type) ?? new(entry.DisplayText, null) : new(entry.DisplayText, null))
            .ToArray(), token);
    }

    private static IReadOnlyList<string> ResourceKeys(WpfIndexSnapshot? index, string? path, Func<string, bool> kind) => index is null ? [] :
        [.. index.Items.Where(item => item.Key is { Length: > 0 } && kind(item.Kind))
            .OrderBy(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Key!).Distinct(StringComparer.Ordinal).Take(500)];

    private void ApplySearch()
    {
        var search = Search.Trim();
        var items = new List<object>();
        foreach (var section in _rows.Where(row => search.Length == 0 || row.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).GroupBy(row => row.Section))
        {
            items.Add(new XamlPropertyGridGroupHeader(section.Key));
            items.AddRange(section);
        }
        Items = items;
    }
}
