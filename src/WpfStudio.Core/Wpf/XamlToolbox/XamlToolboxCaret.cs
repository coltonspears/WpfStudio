namespace WpfStudio.Core.Wpf.XamlToolbox;

/// <summary>Where a caret is in XAML text, as far as inserting an element there is concerned.</summary>
public enum XamlToolboxCaretPlace { Content, StartTag, AttributeValue, EndTag, Comment, Other, OutsideRoot }

/// <summary>
/// The caret's place, and the element it is in: its name, whether it holds a single child or piece of content, and whether it
/// already has one (an element that is not a property element, or text).
/// </summary>
public sealed record XamlToolboxCaretContext(XamlToolboxCaretPlace Place, string? Parent = null, bool ParentTakesOneChild = false, bool ParentHasContent = false)
{
    public bool CanInsert => Place == XamlToolboxCaretPlace.Content;

    /// <summary>Why nothing can be inserted here, said for the status bar; null when an element can go here.</summary>
    public string? Problem => Place switch
    {
        XamlToolboxCaretPlace.Content => null,
        XamlToolboxCaretPlace.StartTag => "The caret is inside a start tag. Move it between elements to insert a control.",
        XamlToolboxCaretPlace.AttributeValue => "The caret is inside an attribute value. Move it between elements to insert a control.",
        XamlToolboxCaretPlace.EndTag => "The caret is inside an end tag. Move it between elements to insert a control.",
        XamlToolboxCaretPlace.Comment => "The caret is inside a comment. Move it between elements to insert a control.",
        XamlToolboxCaretPlace.OutsideRoot => "The caret is outside the root element. Move it inside to insert a control.",
        _ => "The caret is not between elements. Move it there to insert a control."
    };

    /// <summary>The note for an insert into an element that already has its one child; null otherwise.</summary>
    public string? OneChildWarning => Place == XamlToolboxCaretPlace.Content && ParentTakesOneChild && ParentHasContent && Parent is { } parent
        ? $"{parent} takes one child and already has one. Wrap both in a panel, such as a Grid or StackPanel." : null;
}

/// <summary>Classifies a caret in XAML text with a forgiving scan, so text that is being typed and does not parse still answers.</summary>
public static class XamlToolboxCaret
{
    private sealed class Frame(string name)
    {
        public string Name { get; } = name;
        public bool HasContent { get; set; }
    }

    public static XamlToolboxCaretContext Classify(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var stack = new List<Frame>();
        XamlToolboxCaretContext? found = null;
        int foundDepth = -1;
        Frame? parent = null;
        int i = 0;
        while (i <= text.Length)
        {
            // The caret between two pieces of markup, or in text content.
            if (found is null && i == caret)
            {
                if (stack.Count == 0) return new(XamlToolboxCaretPlace.OutsideRoot);
                parent = stack[^1];
                foundDepth = stack.Count;
                found = new(XamlToolboxCaretPlace.Content, parent.Name, XamlToolboxCatalog.TakesOneChild(parent.Name));
            }
            // Once the caret is placed, the scan goes on only until its element ends, to learn whether that element has content.
            if (found is not null && stack.Count < foundDepth) break;
            if (i == text.Length) break;
            char c = text[i];
            if (c != '<')
            {
                if (!char.IsWhiteSpace(c) && stack.Count > 0) stack[^1].HasContent = true;
                i++;
                continue;
            }
            if (Starts(text, i, "<!--"))
            {
                var end = IndexOrEnd(text, "-->", i + 4, 3);
                if (found is null && caret > i && caret < end) return new(XamlToolboxCaretPlace.Comment);
                i = end;
                continue;
            }
            if (Starts(text, i, "<![CDATA["))
            {
                var end = IndexOrEnd(text, "]]>", i + 9, 3);
                if (found is null && caret > i && caret < end) return new(XamlToolboxCaretPlace.Other);
                if (stack.Count > 0) stack[^1].HasContent = true;
                i = end;
                continue;
            }
            if (Starts(text, i, "<?") || Starts(text, i, "<!"))
            {
                var end = IndexOrEnd(text, ">", i + 2, 1);
                if (found is null && caret > i && caret < end) return new(XamlToolboxCaretPlace.Other);
                i = end;
                continue;
            }
            if (Starts(text, i, "</"))
            {
                var end = IndexOrEnd(text, ">", i + 2, 1);
                if (found is null && caret > i && caret < end) return new(XamlToolboxCaretPlace.EndTag);
                var name = text[(i + 2)..Math.Max(i + 2, end - 1)].Trim();
                var match = stack.FindLastIndex(frame => frame.Name == name);
                if (match >= 0) stack.RemoveRange(match, stack.Count - match);
                else if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                i = end;
                continue;
            }
            // A start tag: its name, then attributes whose quoted values may hold '>' and '/'.
            int nameStart = i + 1, nameEnd = nameStart;
            while (nameEnd < text.Length && !char.IsWhiteSpace(text[nameEnd]) && text[nameEnd] is not ('>' or '/' or '<')) nameEnd++;
            var elementName = text[nameStart..nameEnd];
            int j = nameEnd;
            char quote = '\0';
            bool selfClosing = false, closed = false;
            int valueStart = -1;
            for (; j < text.Length; j++)
            {
                char d = text[j];
                if (quote != '\0')
                {
                    if (d == quote)
                    {
                        if (found is null && caret > valueStart && caret <= j) return new(XamlToolboxCaretPlace.AttributeValue);
                        quote = '\0';
                    }
                    continue;
                }
                if (d is '"' or '\'')
                {
                    quote = d;
                    valueStart = j;
                    continue;
                }
                if (d == '<') break; // An unfinished tag: the next tag starts here.
                if (d == '>')
                {
                    selfClosing = j > nameEnd && text[j - 1] == '/';
                    closed = true;
                    j++;
                    break;
                }
            }
            if (found is null && caret > i && (caret < j || !closed && caret == j)) return new(quote != '\0' ? XamlToolboxCaretPlace.AttributeValue : XamlToolboxCaretPlace.StartTag);
            if (elementName.Length > 0)
            {
                // A property element such as Border.Background sets a property of its parent rather than adding a child.
                if (stack.Count > 0 && !elementName.Contains('.', StringComparison.Ordinal)) stack[^1].HasContent = true;
                if (closed && !selfClosing) stack.Add(new Frame(elementName));
            }
            i = Math.Max(j, i + 1);
        }
        if (found is null) return new(XamlToolboxCaretPlace.OutsideRoot);
        return found with { ParentHasContent = parent!.HasContent };
    }

    private static bool Starts(string text, int index, string value) => string.CompareOrdinal(text, index, value, 0, value.Length) == 0;

    private static int IndexOrEnd(string text, string value, int from, int length)
    {
        var index = text.IndexOf(value, Math.Min(from, text.Length), StringComparison.Ordinal);
        return index < 0 ? text.Length : index + length;
    }
}
