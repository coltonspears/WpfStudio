using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.XamlToolbox;
using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf.XamlToolbox;

namespace WpfStudio.App.ViewModels;

/// <summary>The editor's part of Insert control: asking which bindings fit at the caret, and writing the element there.</summary>
public sealed partial class EditorViewModel
{
    /// <summary>The editor's context menu entry: the shell that shows this document opens the palette on it.</summary>
    [RelayCommand]
    private void InsertControl() => XamlToolboxRequests.Request(this);

    /// <summary>Whether a surface shows this document, so an insertion can be a snippet whose fields Tab moves between.</summary>
    internal bool HasSnippetSession => SnippetRequested is not null;

    /// <summary>
    /// The binding names for XAML inserted at <paramref name="caret"/>, learnt from binding completion on a copy of the text;
    /// none when the language worker is away or does not know the DataContext type. The copy is never written anywhere.
    /// </summary>
    internal async Task<XamlToolboxBindings> XamlToolboxBindingsAsync(int caret, CancellationToken token)
    {
        if (!IsXaml || _disposed || !_workspace.IsConnected || _xamlContextUnavailable is not null) return XamlToolboxBindings.None;
        var text = State.Content;
        // The worker refuses a text for this file that differs from the open-buffer snapshot of it, so the copy with the
        // probe goes without this file's own snapshot.
        var path = System.IO.Path.GetFullPath(State.Path);
        var overlays = CaptureResources().Overlays.Where(overlay => !System.IO.Path.GetFullPath(overlay.Path).Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
        var (probe, position) = XamlToolboxBindingProbe.Members(text, caret);
        var members = await AskMembersAsync(probe, position);
        if (members.Members.Count == 0) return XamlToolboxBindings.None;
        var bindings = XamlToolboxCatalog.Bindings(members.Owner, members.Members);
        if (bindings.Collection is not { } collection) return bindings;
        var (itemProbe, itemPosition) = XamlToolboxBindingProbe.ItemMembers(text, caret, collection);
        var items = await AskMembersAsync(itemProbe, itemPosition);
        return bindings with { ItemMembers = items.Members };

        async Task<(IReadOnlyList<XamlToolboxMember> Members, string? Owner)> AskMembersAsync(string document, int offset)
        {
            var result = await _workspace.GetXamlCompletionsAsync(new(State.Path, document, offset, State.Version, XamlProjectPath, overlays), token);
            if (result is not { Available: true, Completion: { } completion }) return ([], null);
            var entries = completion.Items.Where(item => item.Tags.Contains("Property")).ToArray();
            // The type that declares most of them is the DataContext's; inherited members name their base class.
            var owner = entries.Select(item => item.Origin).Where(origin => !string.IsNullOrEmpty(origin)).GroupBy(origin => origin).OrderByDescending(group => group.Count()).FirstOrDefault()?.Key;
            return (XamlToolboxBindingProbe.Parse(entries.Select(item => (item.DisplayText, item.Description))), owner);
        }
    }

    /// <summary>
    /// Writes a planned insertion: the xmlns declaration first when one is needed, then the element as a snippet when a surface
    /// shows the document, or as text with its first value selected when none does.
    /// </summary>
    internal void InsertXamlToolbox(XamlToolboxInsertPlan plan, XamlToolboxNamespaceEdit? declaration)
    {
        if (IsReadOnly || _disposed) return;
        var shift = 0;
        if (declaration is { AddsDeclaration: true })
        {
            ApplySteps([[new TextReplacement(declaration.Offset, 0, declaration.Text)]]);
            if (declaration.Offset <= plan.Offset) shift = declaration.Text.Length;
        }
        if (HasSnippetSession)
        {
            InsertSnippet(new CodeSnippet("", "Insert control", ".xaml", plan.SnippetBody));
            return;
        }
        var offset = Math.Clamp(plan.Offset + shift, 0, State.Content.Length);
        ApplySteps([[new TextReplacement(offset, 0, plan.Text)]]);
        RestoreSelection(offset + plan.SelectionStart + plan.SelectionLength, offset + plan.SelectionStart, plan.SelectionLength);
    }
}
