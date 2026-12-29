using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Peek Definition, and the shell's side of the navigation bar: the member list's shortcut and the places its entries lead to.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>
    /// Shows the definition of the name at the caret in a card under its line, without leaving the file. Several definitions, such as
    /// the parts of a partial class or the implementations of an interface member, are listed beside the code. A name declared in an
    /// assembly shows its signature and documentation. Again on an open card closes it.
    /// </summary>
    [RelayCommand] private Task PeekDefinitionAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { } document) return;
        if (document.Peek is not null) { document.Peek = null; return; }
        if (!document.IsCSharp && !document.IsXaml) { Status = "Peek definition works in C# and XAML files"; return; }
        if (!_workspace.IsConnected) { Status = WhyNoWorker("Peek definition needs the language worker. Open a solution or restart the language service."); return; }
        var state = document.State;
        int caret = state.CaretOffset;
        long version = state.Version;
        bool Moved() => !ReferenceEquals(document, ActiveDocument) || state.Version != version || state.CaretOffset != caret;
        IReadOnlyList<SourceLocation> definitions;
        IReadOnlyList<SourceLocation> implementations = [];
        QuickInfoResult? info = null;
        string? note = null;
        if (document.IsXaml) definitions = await document.XamlDefinitionAsync(caret, _lifetime.Token);
        else
        {
            var result = IsDecompiledSource(document) ? await DecompiledDefinitionResultAsync(document) : await FindCSharpDefinitionAsync(document);
            (definitions, note) = (result.Locations, result.Status);
            if (Moved()) return;
            if (definitions.Count == 1) implementations = await PeekImplementationsAsync(document);
            else if (definitions.Count == 0 && result.Resolved) (definitions, note, info) = await PeekDecompiledAsync(document, caret, note);
        }
        if (Moved()) return;
        if (definitions.Count == 0 && info is null) { Status = note ?? "No definition found to peek at"; return; }
        var targets = definitions.Select(location => Target(location, "Definition"))
            .Concat(implementations.Select(location => Target(location, "Implementation")))
            .DistinctBy(target => (target.Path.ToUpperInvariant(), target.Line)).ToArray();
        document.Peek = new PeekViewModel(caret, ShellViewModel.IdentifierAt(state.Content, caret) ?? "Definition", targets, ReadForPeekAsync,
            target => GuardAsync(() => NavigateAsync(target.Path, target.Line, target.Column)), info);
        if (note is not null) Status = note;

        static PeekTarget Target(SourceLocation location, string kind) => new(location.Path, location.Line, location.Column, kind, location.LineText);
    });

    // An interface member or abstract declaration is peeked at with what implements it, as Go to implementation lists it.
    private async Task<IReadOnlyList<SourceLocation>> PeekImplementationsAsync(EditorViewModel document)
    {
        try
        {
            var state = document.State;
            return await _workspace.FindImplementationsAsync(new(state.Path, state.CaretOffset, state.Version), _lifetime.Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { return []; } // The definition alone still helps.
    }

    /// <summary>The text a peek shows: the open buffer, with its unsaved edits, or the file as saved when it is not too large.</summary>
    private async Task<string?> ReadForPeekAsync(string path, CancellationToken token)
    {
        if (_store.Find(path) is { } open) return open.Content;
        var file = new FileInfo(path);
        if (!file.Exists || file.Length > PeekViewModel.MaximumLength) return null;
        return await SharedFile.ReadAllTextAsync(path, token);
    }

    private IEnumerable<PaletteEntry> NavigationBarCommands()
    {
        yield return Command("Code", "Peek definition", PeekDefinitionCommand, shortcut: "Alt+F12", icon: "Target", detail: "Read the definition in a card under the line, without leaving the file");
        yield return Command("Code", "Show IL", ShowIntermediateLanguageCommand, icon: "Braces", detail: "What the compiler makes of the member at the caret, with the line each part comes from; works in decompiled code too");
        yield return Command("Code", "Members of this type…", OpenMemberListCommand, shortcut: "Alt+M", icon: "Braces", detail: "The navigation bar's member list, or the element's children in XAML");
        yield return Command("Code", "Recent locations…", ShowRecentLocationsCommand, shortcut: "Ctrl+Shift+,", icon: "Clock", detail: "Places edited or visited lately, with their code");
    }

    /// <summary>
    /// Opens the navigation bar's member list with its filter focused, or in XAML the list of the caret's element's children. Without
    /// a bar, because it is turned off or the file is of another kind, the palette lists the file's structure instead.
    /// </summary>
    [RelayCommand] private void OpenMemberList()
    {
        if (ActiveDocument?.RequestMemberList() != true) Palette.OpenOutline();
    }

    /// <summary>Wires what an editor's navigation bar and peek card ask of the shell. Called once for each editor, when it opens.</summary>
    private void ConnectNavigation(EditorViewModel editor) =>
        editor.NavigationChosen += (path, line, column) => _ = GuardAsync(() => NavigateAsync(path, line, column));
}
