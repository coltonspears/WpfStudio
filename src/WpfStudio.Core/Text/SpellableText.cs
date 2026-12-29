using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text;

/// <summary>A word of a text that people read.</summary>
public readonly record struct SpelledWord(int Offset, string Text);

/// <summary>
/// The words of a file whose spelling is worth checking: those of C# comments, of XAML comments and the texts a view shows, and of
/// Markdown and plain text. Names from the code, paths, addresses, code in a comment and words that look like names are left out,
/// because a dictionary knows none of them.
/// </summary>
public static partial class SpellableText
{
    private const int ShortestWord = 4;

    private static readonly char[] Punctuation = [.. ".,;:!?…()[]*\"'“”‘’«»-–—"];
    private static readonly string[] Prose = [".md", ".markdown", ".txt"];
    private static readonly string[] Markup = [".xaml", ".axaml", ".xml", ".resx"];

    public static bool Supports(string extension) => extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)
        || Prose.Contains(extension, StringComparer.OrdinalIgnoreCase) || Markup.Contains(extension, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<SpelledWord> Find(string text, string extension)
    {
        var words = new List<SpelledWord>();
        if (extension.Equals(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var comments = CSharpComments(text);
            var names = Names(text, comments);
            foreach (var (start, end) in comments) Read(text, start, end, names, words, code: true);
        }
        else if (Markup.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            var pieces = MarkupText().Matches(text).Select(match => match.Groups["text"]).Where(piece => piece.Length > 0 && piece.Value[0] != '{').ToArray();
            var names = Names(text, [.. pieces.Select(piece => (piece.Index, piece.Index + piece.Length))]);
            foreach (var piece in pieces) Read(text, piece.Index, piece.Index + piece.Length, names, words, code: true);
        }
        else if (Prose.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            Read(text, 0, text.Length, [], words, code: false);
        }
        return words;
    }

    /// <summary>Where the comments of a C# text are, without the marks they start and end with.</summary>
    internal static IReadOnlyList<(int Start, int End)> CSharpComments(string text)
    {
        var comments = new List<(int, int)>();
        for (int index = 0; index < text.Length;)
        {
            char next = index + 1 < text.Length ? text[index + 1] : '\0';
            switch (text[index])
            {
                case '/' when next == '/':
                    int end = CSharpFolding.LineEnd(text, index);
                    comments.Add((index + 2, end));
                    index = end;
                    break;
                case '/' when next == '*':
                    int close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (close < 0) close = text.Length;
                    comments.Add((index + 2, close));
                    index = Math.Min(text.Length, close + 2);
                    break;
                case '"' or '\'':
                    index = CSharpFolding.SkipLiteral(text, index);
                    break;
                case '@' or '$' when BracketPairs.StringAfterPrefix(text, index) is { } after:
                    index = after;
                    break;
                default:
                    index++;
                    break;
            }
        }
        return comments;
    }

    /// <summary>The parts of every name outside the given pieces, in lower case: "ToolbarRow" gives toolbar and row.</summary>
    private static HashSet<string> Names(string text, IReadOnlyList<(int Start, int End)> pieces)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int from = 0;
        foreach (var (start, end) in pieces.Append((text.Length, text.Length)))
        {
            foreach (var part in NamePart().EnumerateMatches(text.AsSpan(from, start - from)))
                if (part.Length >= ShortestWord) names.Add(text.Substring(from + part.Index, part.Length));
            foreach (var part in Name().EnumerateMatches(text.AsSpan(from, start - from)))
                if (part.Length >= ShortestWord) names.Add(text.Substring(from + part.Index, part.Length));
            from = end;
        }
        return names;
    }

    private static void Read(string text, int start, int end, HashSet<string> names, List<SpelledWord> words, bool code)
    {
        // Tags, addresses and code between backticks become blanks, so what is left keeps its place.
        var piece = NotProse().Replace(text[start..end], match => new string(' ', match.Length));
        foreach (Match line in Line().Matches(piece))
        {
            if (code && LooksLikeCode().IsMatch(line.Value)) continue;
            foreach (Match chunk in Chunk().Matches(line.Value))
            {
                // "Load()" is a name, "(loaded)" a word.
                if (chunk.Value.Contains("()", StringComparison.Ordinal)) continue;
                var trimmed = chunk.Value.TrimStart(Punctuation);
                int skipped = chunk.Length - trimmed.Length;
                trimmed = trimmed.TrimEnd(Punctuation);
                if (!WordsOnly().IsMatch(trimmed)) continue;
                foreach (Match word in Word().Matches(trimmed))
                {
                    int offset = line.Index + chunk.Index + skipped + word.Index;
                    // What something has is spelled as the thing itself.
                    var value = word.Value.EndsWith("'s", StringComparison.Ordinal) || word.Value.EndsWith("’s", StringComparison.Ordinal) ? word.Value[..^2] : word.Value;
                    if (value.Length >= ShortestWord && !names.Contains(value) && !IsTerm(value) && IsProse(value, piece, offset)) words.Add(new(start + offset, value));
                }
            }
        }
    }

    /// <summary>Whether a word is an ordinary one: "IsOpen", "XAML" and a capital inside a sentence are names.</summary>
    private static bool IsProse(string word, string piece, int offset)
    {
        if (word.Skip(1).Any(char.IsUpper)) return false;
        if (!char.IsUpper(word[0])) return true;
        int before = offset - 1;
        bool marked = false;
        while (before >= 0 && !char.IsLetterOrDigit(piece[before]))
        {
            // A sentence ended, or a blank line, a heading's or a list's mark starts another.
            if (piece[before] is '.' or '!' or '?' or ':' || piece[before] == '\n' && marked) return true;
            if (piece[before] is '\n' or '#' or '-' or '*' or '>' or '|') marked = true;
            before--;
        }
        return before < 0;
    }

    private static bool IsTerm(string word) => Terms.Contains(word) || word[^1] == 's' && Terms.Contains(word[..^1]);

    /// <summary>What programmers write that the dictionaries of ordinary language do not have. A plural with s need not be listed.</summary>
    private static readonly HashSet<string> Terms = new("""
        accessor allocator analyzer apphost appsettings args assignee async autocomplete autosave autosquash awaitable backend backport backtick
        basename benchmarked bitmask bitness bitwise boolean bytecode callback callee camelcase cctor changelog checkbox checksum classname
        codebase codegen combobox config coroutine cref csproj ctor customizable datetime debounce debounced debouncer debuggee deduplicate
        deduplicated deserialization deserialize deserialized deserializer deserializes desugar dict diff diffing diffs dispatcher docstring dotnet dropdown
        dropdowns editorconfig endian endianness endpoint enqueue enum enumerable enums env filename filesystem finalizer formatter frontend getter
        gitignore gitattributes globbing goto grpc guid hashset hashtable hostname hotfix hotkey hotspot hover html http https indexer init initializer
        inline inlined inliner inlines inlining instantiation interop invariants json jsonc keymap keystroke keyframe lambda lexer linter linting
        lint localhost lookahead lookbehind lookless makefile marshalled marshaller marshalling mebibyte metadata middleware minified minimap monorepo mscorlib
        msbuild multicast multiline mutex namescope namespace netcoredbg netstandard nettrace noop nuget nullability nullable nullness numstat nupkg
        nuspec onboarding openapi overridable overridden param paramref parameterless parser pathspec performant plugin polyfill postfix precompiled
        preload preloaded prepend prepended prepends prerelease programmatically propname protobuf protoc proxied pseudoconsole pubxml quickfix
        readme readonly rebase rebased rebases rebasing recompile refactor refactored refactoring refactorings reflog regex regexes rerender rerun
        resharper resizable resx roslyn runsettings runtime sandboxed scrollback scrollbar serializable serializer sdk setter sharding
        slnf slnx snapshotted specifier splitter stackalloc stderr stdin stdout struct stylesheet subclass subclassed subdirectory subfolder submodule
        subprocess substring subtree superclass symlink syntactic tempdir templated textbox themeable themed threadpool thumbnail thunk timestamp timespan
        tokenize tokenized tokenizer toolbar toolbox toolchain tooltip traceparent tracepoint transpile treemap treeview tuple typeof unary unboxed unboxing
        uncommitted unencoded unescape unescaped unformatted unhandled unindexed uninitialized unmanaged unpushed unshallow unstage unstaged unstages
        unstaging untracked untyped upsert uri urls usings utf utils validator varargs viewmodel viewport virtualization virtualized virtualizing visualizer
        visualiser vtable webhook webview whitespace wildcard workflow worktree wpf xaml xml xmlns xterm xunit yaml
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    // An XML comment, and the attributes whose text a view shows.
    [GeneratedRegex(@"<!--(?<text>.*?)-->|\b(?:Text|Content|Header|ToolTip|Title|Description|Placeholder|AutomationProperties\.(?:Name|HelpText))\s*=\s*""(?<text>[^""]*)""", RegexOptions.Singleline)]
    private static partial Regex MarkupText();

    // Fenced and inline code, code samples and references of documentation comments, tags, entities, and addresses.
    [GeneratedRegex(@"```.*?(?:```|\z)|`[^`\n]*`|<(c|code)\b[^>]*>.*?</\1>|</?[A-Za-z][^>\n]*>|&\w+;|\b\w+://\S+", RegexOptions.Singleline)]
    private static partial Regex NotProse();

    [GeneratedRegex(@"[^\r\n]+")]
    private static partial Regex Line();

    // Code that was commented out.
    [GeneratedRegex(@"[;{}]\s*$|=>|\w\(\)?|==|&&|\|\|")]
    private static partial Regex LooksLikeCode();

    [GeneratedRegex(@"\S+")]
    private static partial Regex Chunk();

    [GeneratedRegex(@"^\p{L}+(?:['’\-–—]\p{L}+)*$")]
    private static partial Regex WordsOnly();

    [GeneratedRegex(@"\p{L}+(?:['’]\p{L}+)?")]
    private static partial Regex Word();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Name();

    [GeneratedRegex(@"\p{Lu}?\p{Ll}+|\p{Lu}+(?!\p{Ll})")]
    private static partial Regex NamePart();
}
