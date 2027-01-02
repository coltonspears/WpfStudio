using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Snippets;
using WpfStudio.App.Controls.Editor.Help;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls;

/// <summary>Editing commands that act on the control's own caret and document: the quick actions menu and snippets.</summary>
public sealed partial class EditorSurface
{
    private ContextMenu? _quickActions;
    /// <summary>
    /// Ctrl+. in C# and XAML: a menu at the caret listing fixes first, then refactorings. Each opens the change review;
    /// a XAML refactoring that needs a key, attributes or a container asks for them first.
    /// </summary>
    private async Task ShowQuickActionsAsync(EditorViewModel vm)
    {
        if (_quickActions is { } previous) previous.IsOpen = false;
        var view = TextArea.TextView;
        var caret = TextArea.Caret.CalculateCaretRectangle();
        var menu = new ContextMenu
        {
            PlacementTarget = view, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
            HorizontalOffset = caret.Left - view.HorizontalOffset, VerticalOffset = caret.Bottom - view.VerticalOffset
        };
        menu.Items.Add(new MenuItem { Header = new TextBlock { Text = "Finding quick actions…" }, IsEnabled = false });
        _quickActions = menu;
        menu.IsOpen = true;
        // A failure shows as the menu's text below; the menu must not stay on "Finding quick actions…".
        var spelling = Spelling.At(CaretOffset);
        IReadOnlyList<string> corrections = [];
        if (spelling is { } unknown && vm.Preferences?.Spelling is { } checker) corrections = await checker.SuggestAsync(unknown.Word);
        try { await vm.RefreshQuickFixesAsync(CaretOffset); }
        catch (Exception ex) { vm.LanguageStatus = ex.Message; }
        var offered = vm.CodeHelp is { } help ? await help.FindActionsAsync(this.PlaceAt(CaretOffset)) : [];
        if (!ReferenceEquals(_quickActions, menu) || !menu.IsOpen || vm != ViewModel) return;
        menu.Items.Clear();
        if (spelling is { } word) AddSpellingActions(menu, vm, word.Start, word.Word, corrections);
        // A string at the caret can move to a .resx whatever the language worker offers.
        if (vm.CanMoveStringAt(CaretOffset))
            menu.Items.Add(new MenuItem { Header = new TextBlock { Text = "Move to resource…" }, Command = vm.MoveToResourceCommand, ToolTip = "Put this string in a .resx and use the generated property" });
        var entries = (vm.IsXaml
            ? vm.QuickFixes.Select(item => (Fix: true, item.Title, Command: (ICommand)item.ApplyCommand, Parameter: (object)item.Action))
                .Concat(vm.XamlRefactorings.Select(item => (Fix: false, item.Title, Command: (ICommand)item.ApplyCommand, Parameter: (object)item)))
            : vm.CodeActions.Select(item => (Fix: item.IsFix, item.Title, Command: (ICommand)item.ApplyCommand, Parameter: (object)item.Action))).ToArray();
        if (menu.Items.Count != 0 && entries.Length != 0) menu.Items.Add(new Separator());
        bool? fixes = null;
        foreach (var item in entries)
        {
            if (fixes is not null && fixes != item.Fix) menu.Items.Add(new Separator());
            fixes = item.Fix;
            // A TextBlock header keeps underscores in titles from becoming access keys.
            menu.Items.Add(new MenuItem { Header = new TextBlock { Text = item.Title }, Command = item.Command, CommandParameter = item.Parameter, ToolTip = item.Fix ? "Code fix" : "Refactoring" });
        }
        OfferedActions.AddTo(menu, offered, vm);
        if (menu.Items.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = new TextBlock { Text = vm.LanguageStatus is { Length: > 0 } status ? status : "No quick actions here" }, IsEnabled = false });
            return;
        }
        if (menu.Items[0] is MenuItem first) first.Focus();
    }

    /// <summary>
    /// Ctrl+. in a file that WpfStudio has no quick actions for: those of extensions, or else the editor's menu.
    /// </summary>
    /// <param name="vm">The file.</param>
    private async Task ShowActionsOrMenuAsync(EditorViewModel vm)
    {
        if (vm.CodeHelp is not null && await vm.CodeHelp.ProbeActionsAsync(this.PlaceAt(CaretOffset)) is not null)
        {
            await ShowQuickActionsAsync(vm);
        }
        else if (ContextMenu is not null && ReferenceEquals(vm, ViewModel))
        {
            vm.RefreshQuickFixesAsync(CaretOffset).Forget(vm.ReportFault);
            ContextMenu.PlacementTarget = this;
            ContextMenu.IsOpen = true;
        }
    }

    private void AddSpellingActions(ContextMenu menu, EditorViewModel vm, int start, string word, IReadOnlyList<string> corrections)
    {
        if (!IsReadOnly)
            foreach (var correction in corrections)
            {
                var change = new MenuItem { Header = new TextBlock { Text = $"Change to \u201C{correction}\u201D" }, ToolTip = "Spelling" };
                change.Click += (_, _) =>
                {
                    if (Spelling.At(start) is { } still && still == (start, word)) Document.Replace(start, word.Length, correction);
                };
                menu.Items.Add(change);
            }
        var add = new MenuItem { Header = new TextBlock { Text = $"Add \u201C{word}\u201D to your dictionary" }, ToolTip = "It is not underlined again, in any file" };
        add.Click += (_, _) => vm.Preferences?.Spelling?.AddAsync(word).Forget(vm.ReportFault);
        menu.Items.Add(add);
    }
    /// <summary>Expands the snippet whose shortcut is the word before the caret. Returns false to let Tab indent.</summary>
    internal bool TryExpandSnippet()
    {
        if (ViewModel is not { } vm || IsReadOnly || _completion.IsWindowOpen || _completion.IsPending || !TextArea.Selection.IsEmpty
            || !TextArea.StackedInputHandlers.IsEmpty) return false; // An active snippet's fields own Tab.
        if (SnippetCatalog.WordBefore(Text, CaretOffset, out var start) is not { } word || SnippetCatalog.Find(word, vm.State.Extension) is not { } snippet) return false;
        InsertSnippet(snippet, start, CaretOffset - start);
        return true;
    }
    private void InsertRequestedSnippet(CodeSnippet snippet)
    {
        if (IsReadOnly || !Leads) return;
        // A snippet that wraps the selection takes the whole lines the selection touches, re-indented inside it.
        if (!snippet.WrapsSelection || TextArea.Selection.IsEmpty || !SurroundSelection(snippet)) InsertSnippet(snippet, CaretOffset, 0);
        Focus();
    }
    /// <summary>
    /// Surround with: replaces the lines the selection touches with the snippet around them, in one undoable change. The text is
    /// final (the editor's indentation unit and the document's line breaks), so it goes in as it is; the first field is selected.
    /// </summary>
    internal bool SurroundSelection(CodeSnippet snippet)
    {
        var selection = TextArea.Selection.SurroundingSegment;
        int start = selection?.Offset ?? CaretOffset, length = selection?.Length ?? 0;
        if (SnippetSurround.Wrap(Text, start, length, snippet.Body, Options.IndentationString, Options.IndentationSize) is not { } edit) return false;
        var expansion = Expansion(SnippetCatalog.Resolve(SnippetCatalog.Parse(edit.Body), Text, edit.Start), raw: true);
        TextArea.ClearSelection();
        using (Document.RunUpdate())
        {
            Document.Remove(edit.Start, edit.Length);
            CaretOffset = edit.Start;
            expansion.Insert(TextArea);
        }
        TextArea.Caret.BringCaretToView();
        return true;
    }
    private bool InsertRequestedMember(CodeSnippet snippet, string? requiredUsing)
    {
        if (IsReadOnly || !ReferenceEquals(ViewModel, _attached)) return false;
        _completion.CancelPending(); _completion.CloseWindow();
        InsertMemberSnippet(snippet, requiredUsing);
        return true;
    }
    /// <summary>Replaces <paramref name="length"/> characters at <paramref name="start"/> with an interactive snippet: Tab moves between fields, Enter or Esc finishes.</summary>
    internal void InsertSnippet(CodeSnippet snippet, int start, int length)
    {
        var expansion = Expansion(SnippetCatalog.Resolve(SnippetCatalog.Parse(snippet.Body), Text, start), raw: false);
        // One undo step removes both the shortcut and the expansion.
        using (Document.RunUpdate())
        {
            if (length > 0) { Document.Remove(start, length); CaretOffset = start; }
            expansion.Insert(TextArea);
        }
        TextArea.Caret.BringCaretToView();
    }

    /// <summary>The editor's snippet session for the parts: Tab and Shift+Tab move between fields, Enter or Esc finishes at <c>$end$</c>.</summary>
    /// <param name="raw">The literal text is final and goes in as it is; otherwise it is re-indented at the insertion point.</param>
    private static Snippet Expansion(IReadOnlyList<SnippetPart> parts, bool raw)
    {
        var expansion = new Snippet();
        var fields = new Dictionary<string, SnippetReplaceableTextElement>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            switch (part)
            {
                case SnippetLiteral literal when raw: expansion.Elements.Add(new FinalText(literal.Text)); break;
                // Snippet bodies are written with four spaces a level. Tabs become this editor's own indentation as they are inserted.
                case SnippetLiteral literal: expansion.Elements.Add(new SnippetTextElement { Text = SnippetIndentation().Replace(literal.Text, match => new string('\t', match.Length / 4)) }); break;
                case SnippetField field: expansion.Elements.Add(fields[field.Name] = new SnippetReplaceableTextElement { Text = field.Default }); break;
                case SnippetMirror mirror: expansion.Elements.Add(new SnippetBoundElement { TargetElement = fields[mirror.Name] }); break;
                case SnippetCaret: expansion.Elements.Add(new SnippetCaretElement()); break;
                case SnippetSelection when !raw: expansion.Elements.Add(new SnippetSelectionElement()); break;
            }
        }
        return expansion;
    }

    /// <summary>Text inserted exactly as given, without the session's re-indentation of line breaks and tabs.</summary>
    private sealed class FinalText(string text) : SnippetElement
    {
        public override void Insert(InsertionContext context)
        {
            context.Document.Insert(context.InsertionPosition, text);
            context.InsertionPosition += text.Length;
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<=\n)(?:    )+")]
    private static partial System.Text.RegularExpressions.Regex SnippetIndentation();
}
