using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Wpf.XamlAbbreviation;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Writing XAML from an abbreviation, as Emmet does for HTML: <c>sp&gt;btn*2</c> and Alt+Shift+E becomes a StackPanel with
/// two buttons, and Alt+Shift+W puts existing markup inside new markup. The language and the work are in
/// <see cref="XamlAbbreviationExpander"/>; this only reads the editor and applies the result.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>The whole language, short enough for the wrap prompt.</summary>
    internal const string XamlAbbreviationHint =
        "The markup goes inside the innermost element of the abbreviation.\n\n" +
        "> child   + sibling   ^ climb up   ( ) group   *3 repeat\n" +
        "#name x:Name   .Key style   [Margin=8 Content=\"Save all\" IsEnabled] attributes   [Text=@Name] binding   {text} content\n" +
        "$ numbers copies ($$ pads, $@3 from 3, $@- counts down)   Grid[rows=Auto,* cols=*,200]   @r1 @c2 @rs2 @cs3 @dTop\n" +
        "Short names: g sp sph dp wp bd sv vb btn tb tbx lbl cb chk rb lb lv dg ic tc ti gb exp img sep rect el pb sl mi uc";

    // What the wrap prompt offers next time: the last abbreviation used, as a person tends to wrap several pieces alike.
    private string _lastWrapAbbreviation = "bd";

    /// <summary>The palette's entries. They are listed in every file, so that Settings › Shortcuts has them; outside XAML they only say so.</summary>
    private IEnumerable<PaletteEntry> XamlAbbreviationCommands()
    {
        yield return Command("WPF", "Expand XAML abbreviation", ExpandXamlAbbreviationCommand, shortcut: "Alt+Shift+E", icon: "Braces", detail: "In XAML, sp>btn*2 before the caret becomes a StackPanel with two buttons");
        yield return Command("WPF", "Wrap with XAML abbreviation…", WrapWithXamlAbbreviationCommand, shortcut: "Alt+Shift+W", icon: "Braces", detail: "In XAML, puts the selected elements, or the element at the caret, inside new markup");
    }

    private EditorViewModel? XamlAbbreviationDocument(string action)
    {
        if (ActiveDocument is { IsXaml: true, IsReadOnly: false } document) return document;
        Status = $"Open a XAML file to {action}";
        return null;
    }

    /// <summary>Replaces the abbreviation before the caret, or the selected one, with the markup it describes.</summary>
    [RelayCommand]
    private void ExpandXamlAbbreviation()
    {
        if (XamlAbbreviationDocument("expand an abbreviation") is not { } document) return;
        var text = document.State.Content;
        var span = document.SelectionLength > 0
            ? XamlAbbreviationFinder.Trim(text, document.SelectionStart, document.SelectionLength)
            : XamlAbbreviationFinder.Find(text, document.State.CaretOffset);
        if (span is not { } found)
        {
            Status = "Type an abbreviation before the caret, such as sp>btn*2, then press Alt+Shift+E";
            return;
        }
        var abbreviation = text.Substring(found.Start, found.Length);
        if (abbreviation.Contains('\n', StringComparison.Ordinal))
        {
            Status = "An abbreviation is on one line: select only the abbreviation to expand it";
            return;
        }
        var (expansion, error) = XamlAbbreviationExpander.Expand(abbreviation);
        if (expansion is null)
        {
            Status = error!.Describe(abbreviation);
            return;
        }
        document.ReplaceWithXamlAbbreviation(found.Start, found.Length, expansion, asSnippet: true, caretAtEnd: true);
        Status = expansion.Lines.Any(line => line.Segments.Any(segment => segment.IsField))
            ? $"Expanded `{abbreviation}`. Type the empty values; Tab moves between them."
            : $"Expanded `{abbreviation}`";
    }

    /// <summary>Asks for an abbreviation and puts the selected elements, or the element at the caret, inside its innermost element.</summary>
    [RelayCommand]
    private Task WrapWithXamlAbbreviationAsync() => GuardAsync(async () =>
    {
        if (XamlAbbreviationDocument("wrap markup in an abbreviation") is not { } document) return;
        var text = document.State.Content;
        long version = document.State.Version;
        var span = document.SelectionLength > 0
            ? XamlAbbreviationFinder.Trim(text, document.SelectionStart, document.SelectionLength)
            : XamlAbbreviationFinder.ElementAt(text, document.State.CaretOffset);
        if (span is not { } target)
        {
            Status = "Select the elements to wrap, or put the caret in one";
            return;
        }
        var abbreviation = (await _dialogs.PromptAsync("Wrap with XAML abbreviation", XamlAbbreviationHint, _lastWrapAbbreviation))?.Trim();
        if (string.IsNullOrEmpty(abbreviation)) return;
        if (!ReferenceEquals(document, ActiveDocument) || document.State.Version != version)
        {
            Status = "The file changed while the abbreviation was asked for. Wrap again.";
            return;
        }
        var (expansion, error) = XamlAbbreviationExpander.Wrap(abbreviation, XamlAbbreviationFinder.ContentLines(text, target.Start, target.Length));
        if (expansion is null)
        {
            Status = error!.Describe(abbreviation);
            return;
        }
        _lastWrapAbbreviation = abbreviation;
        document.ReplaceWithXamlAbbreviation(target.Start, target.Length, expansion, asSnippet: false, caretAtEnd: false);
        Status = $"Wrapped in `{abbreviation}`";
    });
}
