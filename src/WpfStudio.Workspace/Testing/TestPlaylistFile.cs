using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Workspace.Testing;

/// <summary>
/// One test a playlist names, as Visual Studio's Test Explorer writes it. <paramref name="Name"/> is the fully qualified name of the test
/// method; <paramref name="Case"/> picks out one of its cases, such as NUnit's arguments "(1)" or an xUnit display name, and is empty for
/// the whole test.
/// </summary>
public sealed record TestPlaylistTest(string Name, string Case = "")
{
    /// <summary>What the Tests pane matches the test by: <see cref="TestPlaylistFile.KeyOf"/> of its name.</summary>
    public string Key => TestPlaylistFile.KeyOf(Name);

    /// <summary>The name and its case, for reading.</summary>
    public override string ToString() => Case.Length == 0 ? Name : Case.StartsWith('(') ? Name + Case : $"{Name} ({Case})";
}

/// <summary>A playlist file as it was read.</summary>
/// <param name="Version">"1.0" or "2.0", as the file says; "1.0" when it does not say.</param>
/// <param name="Tests">The tests it names, each once, in the order it names them.</param>
/// <param name="NotUnderstood">
/// What else the file says, in words: rules that choose tests by more than their names, or elements of its own. The Tests pane leaves those
/// out and says so.
/// </param>
public sealed record TestPlaylist(string Path, string Version, IReadOnlyList<TestPlaylistTest> Tests, IReadOnlyList<string> NotUnderstood)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public bool IsVersion1 => !Version.StartsWith("2.", StringComparison.Ordinal);
    /// <summary>
    /// Tests can be added to it and taken out of it here: it is a version 1.0 file, whose other elements stay as they are, or a version 2.0
    /// file whose every rule names tests, which is written again as version 1.0.
    /// </summary>
    public bool IsEditable => IsVersion1 || NotUnderstood.Count == 0;
}

/// <summary>
/// Reads and writes the <c>.playlist</c> files of Visual Studio's Test Explorer. Version 1.0 lists tests by their fully qualified names,
/// <c>&lt;Playlist Version="1.0"&gt;&lt;Add Test="Shop.CartTests.Adds" /&gt;&lt;/Playlist&gt;</c>, and is what this writes. Version 2.0
/// holds rules; those that include tests by name are read, and the others are described in <see cref="TestPlaylist.NotUnderstood"/>.
/// </summary>
public static class TestPlaylistFile
{
    public const string Extension = ".playlist";
    /// <summary>More than anyone picks from a list; the search stops there.</summary>
    public const int MaximumFiles = 100;
    /// <summary>A solution with more folders than this is searched only that far.</summary>
    public const int MaximumFolders = 5_000;
    // A playlist of thousands of tests is a few hundred kilobytes; a far larger file is not one.
    private const long MaximumBytes = 8 * 1024 * 1024;
    private const int MaximumNameLength = 100;
    private const string DisplayNameProperty = "DisplayName";

    // Build output, packages and version control hold copies or nothing of the person's own.
    private static readonly HashSet<string> Skipped = new(["bin", "obj", ".git", ".vs", "node_modules", "packages", "TestResults"], StringComparer.OrdinalIgnoreCase);
    // What Windows does not take in a file name, whatever the machine this runs on.
    private static readonly char[] Forbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private static readonly HashSet<string> Devices = new(["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"], StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ Reading

    /// <summary>Reads the playlist at <paramref name="path"/>. Reads the disk: call it off the UI thread.</summary>
    /// <exception cref="InvalidDataException">The file is not a playlist, or not XML at all; the message says which.</exception>
    public static async Task<TestPlaylist> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (new FileInfo(path).Length > MaximumBytes) throw new InvalidDataException($"{Path.GetFileName(path)} is too large to be a playlist.");
        return Parse(path, await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Reads a playlist's text; <paramref name="path"/> only names it.</summary>
    /// <exception cref="InvalidDataException">The text is not a playlist, or not XML at all; the message says which.</exception>
    public static TestPlaylist Parse(string path, string text)
    {
        var root = Load(path, text).Root!;
        var version = ((string?)root.Attribute("Version"))?.Trim() is { Length: > 0 } written ? written : "1.0";
        var tests = new List<TestPlaylistTest>();
        var notUnderstood = new List<string>();
        bool hasRules = root.Elements().Any(element => element.Name.LocalName == "Rule");
        if (!version.StartsWith("1.", StringComparison.Ordinal) && !version.StartsWith("2.", StringComparison.Ordinal))
            notUnderstood.Add($"version {version}, which is newer than this reader; what it names by test is read");
        if (version.StartsWith("2.", StringComparison.Ordinal) || hasRules) ReadRules(root, tests, notUnderstood);
        else ReadAdds(root, tests, notUnderstood);
        var seen = new HashSet<(string, string)>();
        return new(path, version, [.. tests.Where(test => seen.Add((test.Key, test.Case)))], [.. notUnderstood.Distinct(StringComparer.Ordinal)]);
    }

    private static XDocument Load(string path, string text)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true });
            document = XDocument.Load(reader);
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a playlist: it cannot be read as XML ({exception.Message})", exception);
        }
        if (document.Root?.Name.LocalName != "Playlist") throw new InvalidDataException($"{Path.GetFileName(path)} is not a Test Explorer playlist: it does not start with <Playlist>.");
        return document;
    }

    /// <summary>Version 1.0: an Add for each test. Anything else is kept when the file is written, and named.</summary>
    private static void ReadAdds(XElement root, List<TestPlaylistTest> tests, List<string> notUnderstood)
    {
        foreach (var element in root.Elements())
        {
            if (element.Name.LocalName == "Add" && ((string?)element.Attribute("Test"))?.Trim() is { Length: > 0 } test) tests.Add(Split(test));
            else notUnderstood.Add(element.Name.LocalName == "Add" ? "an <Add> without a test name" : $"an element <{element.Name.LocalName}>");
        }
    }

    /// <summary>
    /// Version 2.0: the Includes rule, a tree of rules for the solution, each project, namespace and class, down to each test by its fully
    /// qualified name and display names. A level with nothing below it takes in every test there, now and later, which is not a list of
    /// names; neither is a rule on a trait, an outcome or a framework, nor an Excludes rule.
    /// </summary>
    private static void ReadRules(XElement root, List<TestPlaylistTest> tests, List<string> notUnderstood)
    {
        foreach (var element in root.Elements())
        {
            var name = (string?)element.Attribute("Name") ?? "";
            if (element.Name.LocalName != "Rule") notUnderstood.Add($"an element <{element.Name.LocalName}>");
            else if (name.Equals("Includes", StringComparison.OrdinalIgnoreCase)) Include(element, new(), tests, notUnderstood);
            else if (!element.HasElements) continue;
            else notUnderstood.Add(name.Equals("Excludes", StringComparison.OrdinalIgnoreCase) ? "a rule that leaves tests out (Excludes)" : $"a rule named {(name.Length > 0 ? name : "without a name")}");
        }
    }

    private sealed record Scope(bool Solution = false, string? Project = null, string? Namespace = null, string? Class = null);

    private static void Include(XElement rule, Scope scope, List<TestPlaylistTest> tests, List<string> notUnderstood)
    {
        string? test = null;
        var displayNames = new List<string>();
        foreach (var element in rule.Elements())
        {
            if (element.Name.LocalName == "Rule") continue;
            if (element.Name.LocalName != "Property")
            {
                notUnderstood.Add($"an element <{element.Name.LocalName}>");
                continue;
            }
            var (name, value) = PropertyOf(element);
            switch (name)
            {
                case "Solution":
                    scope = scope with { Solution = true };
                    break;
                case "Project":
                    scope = scope with { Project = value };
                    break;
                case "Namespace":
                    scope = scope with { Namespace = value };
                    break;
                case "Class":
                    scope = scope with { Class = value };
                    break;
                case "TestWithNormalizedFullyQualifiedName" or "FullyQualifiedName":
                    test = value;
                    break;
                case DisplayNameProperty:
                    displayNames.Add(value);
                    break;
                default:
                    notUnderstood.Add(Describe(name, value));
                    break;
            }
        }
        var nested = rule.Elements().Where(element => element.Name.LocalName == "Rule").ToArray();
        if (test is { Length: > 0 })
        {
            // Below a test only its display names, one for each case it includes.
            foreach (var element in nested.SelectMany(child => child.DescendantsAndSelf()))
            {
                if (element.Name.LocalName == "Rule") continue;
                var (name, value) = element.Name.LocalName == "Property" ? PropertyOf(element) : ("", "");
                if (name == DisplayNameProperty) displayNames.Add(value);
                else notUnderstood.Add(element.Name.LocalName == "Property" ? Describe(name, value) : $"an element <{element.Name.LocalName}>");
            }
            var named = Split(test);
            var cases = displayNames.Where(display => display.Length > 0).Select(display => CaseOf(display, named)).Distinct(StringComparer.Ordinal).ToArray();
            if (cases.Length == 0 || cases.Contains("")) tests.Add(named);
            else tests.AddRange(cases.Select(@case => named with { Case = @case }));
            return;
        }
        if (displayNames.Count > 0) notUnderstood.AddRange(displayNames.Select(display => $"tests whose display name is {display}"));
        if (nested.Length > 0)
        {
            foreach (var child in nested) Include(child, scope, tests, notUnderstood);
            return;
        }
        // Every test at this level, including those written later.
        var type = scope.Class is { Length: > 0 } className ? (scope.Namespace is { Length: > 0 } space ? space + "." + className : className) : null;
        var every = type is not null ? $"every test of the class {type}"
            : scope.Namespace is { Length: > 0 } inNamespace ? $"every test in the namespace {inNamespace}"
            : scope.Project is { Length: > 0 } project ? $"every test of the project {project}"
            : scope.Solution ? "every test of the solution" : null;
        if (every is not null) notUnderstood.Add(every);
    }

    private static (string Name, string Value) PropertyOf(XElement property) => (((string?)property.Attribute("Name"))?.Trim() ?? "", ((string?)property.Attribute("Value"))?.Trim() ?? "");

    private static string Describe(string property, string value) => property switch
    {
        "Trait" => $"tests with the trait {value}",
        "OutcomeFilter" or "Outcome" => $"tests whose last outcome is {value}",
        "TargetFramework" => $"tests for the framework {value}",
        "" => "a rule without a property name",
        _ => value.Length > 0 ? $"a rule on {property} = {value}" : $"a rule on {property}",
    };

    /// <summary>What a display name says beyond the test, as the Tests pane names a case; empty when it is the test itself.</summary>
    private static string CaseOf(string displayName, TestPlaylistTest test)
    {
        if (displayName == test.Name) return "";
        int dot = LastDot(test.Name);
        var name = new TestName(dot > 0 ? test.Name[..dot] : "", test.Name[(dot + 1)..]);
        return displayName == name.Method ? "" : TrxReader.CaseOf(displayName, name);
    }

    // ------------------------------------------------------------------ Names

    /// <summary>
    /// Takes a name as a playlist writes it apart: the test method's full name, and the arguments of one case after it, as NUnit puts them
    /// into the name ("Shop.CartTests.Many(1)"). Arguments of an NUnit fixture stand between the class and the method and stay in the name;
    /// so does what stands between angle brackets, as in "Shop.Box&lt;System.Int32&gt;.Adds".
    /// </summary>
    public static TestPlaylistTest Split(string written)
    {
        var text = written.Trim();
        int angle = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '<') angle++;
            else if (c == '>' && angle > 0) angle--;
            else if (c == '(' && angle == 0)
            {
                int close = Closing(text, i);
                if (close > 0 && close + 1 < text.Length && text[close + 1] == '.')
                {
                    i = close;
                    continue;
                }
                return new(text[..i].TrimEnd(), text[i..]);
            }
        }
        return new(text);
    }

    /// <summary>
    /// The name a test is matched by, whoever wrote it: a nested type after a dot rather than a plus, without the type arguments or arity of
    /// a generic type ("&lt;System.Int32&gt;", "`1") and without the arguments of an NUnit fixture, since adapters write those differently.
    /// Both the playlist's names and the Tests pane's go through it.
    /// </summary>
    public static string KeyOf(string name)
    {
        var key = new StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c == '(' && Closing(name, i) is var close and > 0)
            {
                i = close;
                continue;
            }
            if (c == '<' && ClosingAngle(name, i) is var angle and > 0)
            {
                i = angle;
                continue;
            }
            if (c == '`')
            {
                while (i + 1 < name.Length && char.IsAsciiDigit(name[i + 1])) i++;
                continue;
            }
            if (!char.IsWhiteSpace(c)) key.Append(c == '+' ? '.' : c);
        }
        return key.ToString();
    }

    private static int ClosingAngle(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>The bracket that closes the one at <paramref name="open"/>, past quoted arguments; -1 when none does.</summary>
    private static int Closing(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '"' or '\'')
            {
                // A quoted argument can hold brackets; a backslash escapes the next character.
                for (i++; i < text.Length && text[i] != c; i++) if (text[i] == '\\') i++;
                continue;
            }
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>The dot before a method's name: the last one outside angle brackets and arguments.</summary>
    internal static int LastDot(string name)
    {
        int depth = 0, last = -1;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c is '<' or '(' or '[') depth++;
            else if (c is '>' or ')' or ']' && depth > 0) depth--;
            else if (c == '.' && depth == 0) last = i;
        }
        return last;
    }

    // ------------------------------------------------------------------ Writing

    /// <summary>A new version 1.0 playlist naming <paramref name="tests"/>, each once.</summary>
    public static string Create(IEnumerable<string> tests)
    {
        var root = new XElement("Playlist", new XAttribute("Version", "1.0"));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var test in tests.Select(test => test.Trim()).Where(test => test.Length > 0 && keys.Add(KeyOf(test) + Split(test).Case))) root.Add(Adding(test));
        return Write(new XDocument(root));
    }

    /// <summary>
    /// The text of <paramref name="playlist"/>, which <paramref name="text"/> is, with <paramref name="add"/> added and every test whose key
    /// is in <paramref name="removeKeys"/> taken out, with all of its cases. A test the playlist already names is not added again. A version
    /// 1.0 file keeps everything else it holds; a version 2.0 file is written as version 1.0, which Test Explorer reads as well, and then
    /// names each test whole.
    /// </summary>
    /// <exception cref="InvalidOperationException">It is a version 2.0 file with rules that are more than names, which writing it would lose.</exception>
    public static string Edit(TestPlaylist playlist, string text, IEnumerable<string> add, IEnumerable<string> removeKeys)
    {
        var removed = removeKeys.ToHashSet(StringComparer.Ordinal);
        if (!playlist.IsVersion1)
        {
            if (!playlist.IsEditable)
                throw new InvalidOperationException($"{playlist.Name} has rules that choose tests by more than their names ({string.Join("; ", playlist.NotUnderstood)}). Changing it here would lose them: change it in Visual Studio, or make a new playlist.");
            return Create(playlist.Tests.Where(test => !removed.Contains(test.Key)).Select(test => test.Name).Concat(add));
        }
        var document = Load(playlist.Path, text);
        var root = document.Root!;
        foreach (var element in root.Elements().Where(element => element.Name.LocalName == "Add").ToArray())
            if (((string?)element.Attribute("Test"))?.Trim() is { Length: > 0 } test && removed.Contains(KeyOf(Split(test).Name))) element.Remove();
        var named = root.Elements().Where(element => element.Name.LocalName == "Add").Select(element => ((string?)element.Attribute("Test"))?.Trim() ?? "")
            .Where(test => test.Length > 0).Select(test => KeyOf(Split(test).Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var test in add.Select(test => test.Trim()).Where(test => test.Length > 0 && named.Add(KeyOf(Split(test).Name)))) root.Add(Adding(test));
        return Write(document);
    }

    /// <summary>The text as a file holds it: UTF-8, indented, with Windows line ends.</summary>
    public static byte[] Encode(string text) => new UTF8Encoding(false).GetBytes(text);

    private static XElement Adding(string test) => new("Add", new XAttribute("Test", test));

    private static string Write(XDocument document)
    {
        var settings = new XmlWriterSettings { Indent = true, IndentChars = "  ", NewLineChars = "\r\n", OmitXmlDeclaration = document.Declaration is null, Encoding = new UTF8Encoding(false) };
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings)) document.Save(writer);
        return Encoding.UTF8.GetString(stream.ToArray()) + "\r\n";
    }

    // ------------------------------------------------------------------ Names of new files

    /// <summary>
    /// Why <paramref name="name"/> cannot name a new playlist, or null when it can: it is empty, holds a character Windows does not take in a
    /// file name, ends with a dot, is the name of a device, is too long, or another playlist in <paramref name="taken"/> has it already.
    /// Windows does not tell upper from lower case in file names, so neither does this.
    /// </summary>
    public static string? NameProblem(string name, IEnumerable<string> taken)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return "Type a name for the playlist.";
        foreach (char c in trimmed)
        {
            if (char.IsControl(c)) return "A file name cannot hold a control character.";
            if (Array.IndexOf(Forbidden, c) >= 0) return $"A file name cannot hold the character {c}.";
        }
        if (trimmed.EndsWith('.')) return "A file name cannot end with a dot.";
        if (Devices.Contains(trimmed.Split('.')[0].TrimEnd())) return $"Windows keeps the name {trimmed.Split('.')[0]} for a device. Choose another.";
        if (trimmed.Length > MaximumNameLength) return $"Choose a shorter name: at most {MaximumNameLength} characters.";
        if (taken.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) return $"There is a playlist named {trimmed} already.";
        return null;
    }

    // ------------------------------------------------------------------ Finding them

    /// <summary>
    /// Every <c>*.playlist</c> file under <paramref name="root"/>, sorted by path, leaving out build output, packages and version control.
    /// Stops after <see cref="MaximumFiles"/> files or <see cref="MaximumFolders"/> folders, and says so. Folders that cannot be read are
    /// passed over. Reads the disk: call it off the UI thread.
    /// </summary>
    public static (IReadOnlyList<string> Paths, bool IsCut) Find(string root, CancellationToken cancellationToken = default)
    {
        var found = new List<string>();
        if (!Directory.Exists(root)) return (found, false);
        var pending = new Stack<string>([root]);
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.ReparsePoint };
        int folders = 0;
        while (pending.Count > 0 && found.Count < MaximumFiles && folders < MaximumFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            folders++;
            try
            {
                found.AddRange(Directory.EnumerateFiles(directory, "*" + Extension, options).Where(path => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)));
                foreach (var child in Directory.EnumerateDirectories(directory, "*", options))
                    if (!Skipped.Contains(Path.GetFileName(child))) pending.Push(child);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // Gone or locked meanwhile.
        }
        return ([.. found.Order(StringComparer.OrdinalIgnoreCase).Take(MaximumFiles)], pending.Count > 0 || found.Count > MaximumFiles);
    }
}
