namespace WpfStudio.Core.Wpf.XamlAbbreviation;

/// <summary>
/// Reads an abbreviation such as <c>Grid[rows=Auto,* cols=*,200]&gt;sp@r1&gt;btn{Save}+btn{Cancel}</c> into a tree of elements
/// and groups. <c>&gt;</c> goes into the element before it, <c>+</c> writes a sibling, <c>^</c> climbs out one level (and stays
/// at the top when there is nothing left to climb), <c>( )</c> groups and <c>*n</c> repeats.
/// </summary>
public static class XamlAbbreviationParser
{
    /// <summary>An element's attributes and text may hold this many characters; an abbreviation is typed on one line.</summary>
    public const int MaximumLength = 4000;

    /// <summary>The top-level nodes of <paramref name="abbreviation"/>, or why it cannot be read.</summary>
    public static (IReadOnlyList<XamlAbbreviationNode>? Nodes, XamlAbbreviationError? Error) Parse(string abbreviation)
    {
        ArgumentNullException.ThrowIfNull(abbreviation);
        if (abbreviation.Length == 0) return (null, new("Type an abbreviation, such as sp>btn*2,", 1));
        if (abbreviation.Length > MaximumLength) return (null, new($"An abbreviation is at most {MaximumLength} characters; this one ends", abbreviation.Length));
        var reader = new Reader(abbreviation);
        try
        {
            var root = new XamlAbbreviationGroupNode(1);
            reader.Sequence(root);
            if (!reader.AtEnd) throw reader.Unexpected();
            return (root.ChildList, null);
        }
        catch (XamlAbbreviationParseException exception)
        {
            return (null, exception.Error);
        }
    }

    private sealed class XamlAbbreviationParseException(XamlAbbreviationError error) : Exception(error.Message)
    {
        public XamlAbbreviationError Error { get; } = error;
    }

    private sealed class Reader(string text)
    {
        private int _index;
        public bool AtEnd => _index >= text.Length;
        private char Current => _index < text.Length ? text[_index] : '\0';
        private char Peek(int ahead) => _index + ahead < text.Length ? text[_index + ahead] : '\0';

        // Positions count from 1, and the end of the text is the position after its last character.
        private static XamlAbbreviationParseException Fail(string message, int index) => new(new($"{message} at {index + 1}", index + 1));
        private static XamlAbbreviationParseException FailAbout(string message, int index) => new(new(message, index + 1));

        public XamlAbbreviationParseException Unexpected() => Current switch
        {
            ' ' or '\t' => Fail("Unexpected space", _index),
            ')' => Fail("Unexpected )", _index),
            _ => Fail($"Unexpected {Current}", _index),
        };

        /// <summary>Terms joined by operators, until the end or a closing parenthesis.</summary>
        public void Sequence(XamlAbbreviationGroupNode container)
        {
            var path = new List<XamlAbbreviationNode> { container };
            while (true)
            {
                var node = Term();
                path[^1].ChildList.Add(node);
                if (AtEnd || Current == ')') return;
                switch (Current)
                {
                    case '>':
                        if (node is XamlAbbreviationGroupNode) throw Fail("A group has no children of its own: put them inside its parentheses", _index);
                        path.Add(node);
                        _index++;
                        break;
                    case '+':
                        _index++;
                        break;
                    case '^':
                        // Climbing past the top stays at the top, as typing one ^ too many should not lose the rest.
                        while (Current == '^')
                        {
                            if (path.Count > 1) path.RemoveAt(path.Count - 1);
                            _index++;
                        }
                        break;
                    default:
                        throw Unexpected();
                }
            }
        }

        private XamlAbbreviationNode Term()
        {
            if (Current == '(')
            {
                int open = _index++;
                var group = new XamlAbbreviationGroupNode(open + 1);
                Sequence(group);
                if (Current != ')') throw FailAbout($"Expected ) to close the group opened at {open + 1}", AtEnd ? text.Length : _index);
                _index++;
                if (Current == '*') group.Repeat = Repeat();
                return group;
            }
            if (!IsNameStart(Current)) throw Fail("Expected an element name", _index);
            return Element();
        }

        private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';
        private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c is '_' or ':';

        private XamlAbbreviationElementNode Element()
        {
            int start = _index;
            while (IsNamePart(Current)) _index++;
            // Owner.Member is a property element (Grid.RowDefinitions); after a short name, .Key is a style (btn.Primary).
            while (Current == '.' && IsNameStart(Peek(1)) && !XamlAbbreviationNames.ShortNames.ContainsKey(text[start.._index]))
            {
                _index++;
                while (IsNamePart(Current)) _index++;
            }
            var written = text[start.._index];
            var element = new XamlAbbreviationElementNode(start + 1, written, XamlAbbreviationNames.ShortNames.GetValueOrDefault(written) ?? written);
            var set = new HashSet<string>(StringComparer.Ordinal);
            void Claim(string name, int at)
            {
                if (!set.Add(name)) throw Fail($"{name} is set twice", at);
            }
            bool repeated = false;
            while (true)
            {
                int at = _index;
                switch (Current)
                {
                    case '#':
                        _index++;
                        var name = Word(allowDash: false);
                        if (name.Length == 0) throw Fail("Expected a name after #", _index);
                        Claim("x:Name", at);
                        element.PartList.Add(new(XamlAbbreviationPartKind.Name, "x:Name", name, at + 1));
                        break;
                    case '.':
                        _index++;
                        var key = Word(allowDash: true);
                        if (key.Length == 0) throw Fail("Expected a resource key after .", _index);
                        Claim("Style", at);
                        element.PartList.Add(new(XamlAbbreviationPartKind.Style, "Style", key, at + 1));
                        break;
                    case '[':
                        Attributes(element, Claim);
                        break;
                    case '{':
                        _index++;
                        int depth = 0, textStart = _index;
                        while (!AtEnd && (Current != '}' || depth > 0))
                        {
                            if (Current == '{') depth++; else if (Current == '}') depth--;
                            _index++;
                        }
                        if (AtEnd) throw FailAbout($"Expected }} to close the text opened at {at + 1}", text.Length);
                        if (element.Text is not null) throw Fail("The text is set twice", at);
                        if (XamlAbbreviationNames.ContentProperty(element.TypeName) is { } property) Claim(property, at);
                        element.Text = text[textStart.._index];
                        _index++;
                        break;
                    case '@':
                        Attached(element, Claim);
                        break;
                    case '*':
                        if (repeated) throw Fail("The repeat is set twice", at);
                        element.Repeat = Repeat();
                        repeated = true;
                        break;
                    default:
                        return element;
                }
            }
        }

        private int Repeat()
        {
            int star = _index++, start = _index;
            while (char.IsAsciiDigit(Current)) _index++;
            if (_index == start) throw Fail("Expected a number after *", _index);
            if (!int.TryParse(text.AsSpan(start, _index - start), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) || count > XamlAbbreviationExpander.MaximumElements)
                throw Fail($"Repeat at most {XamlAbbreviationExpander.MaximumElements} times", star);
            if (count == 0) throw Fail("Repeat at least once", star);
            return count;
        }

        /// <summary>A name or key, with <c>$</c> numbering in it.</summary>
        private string Word(bool allowDash)
        {
            int start = _index;
            while (!AtEnd)
            {
                if (char.IsLetterOrDigit(Current) || Current == '_' || (allowDash && Current == '-')) _index++;
                else if (Current == '\\' && Peek(1) == '$') _index += 2;
                else if (Current == '$') SkipNumbering();
                else break;
            }
            return text[start.._index];
        }

        /// <summary>Moves past <c>$$</c>, <c>$@3</c>, <c>$@-</c> or <c>$@-3</c>. An @ that is not followed by - or a digit is not part of it.</summary>
        private void SkipNumbering()
        {
            while (Current == '$') _index++;
            if (Current == '@' && (Peek(1) == '-' || char.IsAsciiDigit(Peek(1))))
            {
                _index++;
                if (Current == '-') _index++;
                while (char.IsAsciiDigit(Current)) _index++;
            }
        }

        private void Attached(XamlAbbreviationElementNode element, Action<string, int> claim)
        {
            int at = _index++;
            string property;
            if (Current == 'r' && Peek(1) == 's')
            {
                property = "Grid.RowSpan";
                _index += 2;
            }
            else if (Current == 'c' && Peek(1) == 's')
            {
                property = "Grid.ColumnSpan";
                _index += 2;
            }
            else if (Current == 'r')
            {
                property = "Grid.Row";
                _index++;
            }
            else if (Current == 'c')
            {
                property = "Grid.Column";
                _index++;
            }
            else if (Current == 'd')
            {
                _index++;
                int start = _index;
                while (char.IsLetter(Current)) _index++;
                var side = text[start.._index];
                if (side.Length == 0) throw Fail("Expected Left, Top, Right or Bottom after @d", _index);
                var dock = new[] { "Left", "Top", "Right", "Bottom" }.FirstOrDefault(name => name.Equals(side, StringComparison.OrdinalIgnoreCase))
                    ?? throw Fail($"Dock is Left, Top, Right or Bottom, not {side},", start);
                claim("DockPanel.Dock", at);
                element.PartList.Add(new(XamlAbbreviationPartKind.Attached, "DockPanel.Dock", dock, at + 1));
                return;
            }
            else throw Fail("Expected r, c, rs, cs or d after @", _index);
            int valueStart = _index;
            while (char.IsAsciiDigit(Current) || Current == '$')
            {
                if (Current == '$') SkipNumbering(); else _index++;
            }
            if (_index == valueStart) throw Fail($"Expected a number after {text[at.._index]}", _index);
            claim(property, at);
            element.PartList.Add(new(XamlAbbreviationPartKind.Attached, property, text[valueStart.._index], at + 1));
        }

        private void Attributes(XamlAbbreviationElementNode element, Action<string, int> claim)
        {
            int open = _index++;
            bool grid = element.TypeName == "Grid";
            while (true)
            {
                while (Current is ' ' or '\t') _index++;
                if (AtEnd) throw FailAbout($"Expected ] to close the attributes opened at {open + 1}", text.Length);
                if (Current == ']')
                {
                    _index++;
                    return;
                }
                int nameStart = _index;
                if (IsNameStart(Current)) while (IsNamePart(Current) || Current is '.' or '-') _index++;
                if (_index == nameStart) throw Fail("Expected an attribute name", _index);
                var name = text[nameStart.._index];
                XamlAbbreviationPart part;
                if (Current != '=') part = new(XamlAbbreviationPartKind.EmptyAttribute, name, "", nameStart + 1);
                else
                {
                    _index++;
                    if (Current is '"' or '\'')
                    {
                        char quote = Current;
                        int quoteAt = _index++, valueStart = _index;
                        while (!AtEnd && Current != quote) _index++;
                        if (AtEnd) throw FailAbout($"Expected {quote} to close the value opened at {quoteAt + 1}", text.Length);
                        part = new(XamlAbbreviationPartKind.Attribute, name, text[valueStart.._index], nameStart + 1);
                        _index++;
                    }
                    else
                    {
                        bool binding = Current == '@';
                        if (binding) _index++;
                        int valueStart = _index, depth = 0;
                        while (!AtEnd && (depth > 0 || (Current is not (' ' or '\t' or ']'))))
                        {
                            if (Current is '{' or '[') depth++;
                            else if (Current is '}' or ']') depth--;
                            _index++;
                        }
                        var value = text[valueStart.._index];
                        if (binding && value.Length == 0) throw Fail("Expected a binding path after @", _index);
                        part = new(binding ? XamlAbbreviationPartKind.Binding : value.Length == 0 ? XamlAbbreviationPartKind.EmptyAttribute : XamlAbbreviationPartKind.Attribute, name, value, nameStart + 1);
                    }
                }
                if (!AtEnd && Current is not (' ' or '\t' or ']')) throw Fail("Expected a space or ] after the value", _index);
                if (grid && name is "rows" or "cols" && part.Kind == XamlAbbreviationPartKind.Attribute)
                {
                    claim(name, nameStart);
                    var sizes = part.Value.Split(',').Select(size => size.Trim()).ToArray();
                    if (sizes.Any(size => size.Length == 0)) throw Fail(name == "rows" ? "Expected a height for every row" : "Expected a width for every column", nameStart);
                    if (name == "rows") element.Rows = sizes; else element.Columns = sizes;
                    continue;
                }
                claim(name, nameStart);
                element.PartList.Add(part);
            }
        }
    }
}
