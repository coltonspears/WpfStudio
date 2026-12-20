using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace WpfStudio.Core.Projects;

/// <summary>A launch profile as the properties page edits it. Environment variables keep the order they are listed in.</summary>
public sealed record LaunchProfileData(string Name, string? CommandName, string? ExecutablePath, string? CommandLineArgs, string? WorkingDirectory,
    IReadOnlyList<KeyValuePair<string, string>> Environment);

/// <summary>
/// The wanted state of one profile. <paramref name="OriginalName"/> is the name it had in the file, null for a new profile;
/// <paramref name="CopyOf"/> names the profile (by its name in the file) a new one duplicates, whose other settings it keeps.
/// </summary>
public sealed record LaunchProfileEdit(string? OriginalName, LaunchProfileData Profile, string? CopyOf = null);

/// <summary>
/// Reads and edits Properties/launchSettings.json in place. Like the project file, it is edited as text: only the members
/// that change are rewritten, so comments, unknown settings (iisSettings, hotReloadEnabled, …) and the file's layout stay as
/// they were. It is never written back from a model.
/// </summary>
public sealed class LaunchSettingsDocument
{
    private static readonly JsonSerializerOptions StringOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    /// <summary>The settings a profile edit writes. Any other member of a profile is left as it is.</summary>
    private static readonly string[] EditedKeys = ["commandName", "executablePath", "commandLineArgs", "workingDirectory"];
    private readonly Node _root;

    private LaunchSettingsDocument(string text)
    {
        Text = text;
        NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : text.Contains('\n') ? "\n" : "\r\n";
        _root = new Parser(text).ParseDocument();
        if (_root.Kind != NodeKind.Object) throw new FormatException("launchSettings.json must hold a JSON object.");
    }

    /// <summary>The text of a new file: an empty profile list, in Windows line endings like Visual Studio writes it.</summary>
    public const string Empty = "{\r\n  \"profiles\": {\r\n  }\r\n}\r\n";

    /// <summary>Parses the file's text. An empty text stands for a file that does not exist yet.</summary>
    public static LaunchSettingsDocument Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) text = Empty;
        // The strict reader decides validity; the span parser below then only has to find things in valid text.
        using (JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })) { }
        return new(text);
    }

    public string Text { get; }
    private string NewLine { get; }

    private Node? Profiles => _root.Member("profiles") is { Kind: NodeKind.Object } profiles ? profiles : null;

    public IReadOnlyList<LaunchProfileData> ReadProfiles()
    {
        if (Profiles is not { } profiles) return [];
        return [.. profiles.Members.Where(member => member.Value.Kind == NodeKind.Object).Select(member =>
        {
            string? Read(string key) => member.Value.Member(key) is { } value ? value.Scalar : null;
            var environment = member.Value.Member("environmentVariables") is { Kind: NodeKind.Object } variables
                ? variables.Members.Select(variable => new KeyValuePair<string, string>(variable.Name, variable.Value.Scalar ?? "")).ToArray() : [];
            return new LaunchProfileData(member.Name, Read("commandName"), Read("executablePath"), Read("commandLineArgs"), Read("workingDirectory"), environment);
        })];
    }

    /// <summary>
    /// The file's text with the profile list changed to <paramref name="edits"/>, in that order of preference: profiles missing
    /// from it are deleted, renamed ones renamed, new ones added (copies keep every setting of their source), and each profile's
    /// command, executable, arguments, working directory and environment set. The first edit becomes the first profile, which
    /// is the one <c>dotnet run</c> and the Run toolbar use by default; the others keep their places.
    /// </summary>
    public string With(IReadOnlyList<LaunchProfileEdit> edits)
    {
        var names = edits.Select(edit => edit.Profile.Name).ToArray();
        if (names.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Every launch profile needs a name.");
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length) throw new ArgumentException("Two launch profiles have the same name.");
        var document = EnsureProfiles();
        var existing = document.ReadProfiles().Select(profile => profile.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var edit in edits)
            if (edit.OriginalName != null && !existing.Contains(edit.OriginalName)) throw new InvalidOperationException($"The profile '{edit.OriginalName}' is no longer in launchSettings.json. Reopen project properties.");
        // A copy's source is read before anything changes: it may be renamed or deleted in the same edit.
        var sources = edits.Where(edit => edit.OriginalName == null && edit.CopyOf != null).Select(edit => edit.CopyOf!).Distinct(StringComparer.Ordinal)
            .Where(name => document.Profiles!.Member(name) != null)
            .ToDictionary(name => name, name =>
            {
                var original = document.Profiles!.Member(name)!;
                return document.Text[original.Start..original.End];
            }, StringComparer.Ordinal);
        var kept = edits.Where(edit => edit.OriginalName != null).Select(edit => edit.OriginalName!).ToHashSet(StringComparer.Ordinal);
        foreach (var name in existing.Where(name => !kept.Contains(name))) document = Parse(document.RemoveMember(document.Profiles!, name));
        // Renames go through temporary names, so swapping two names, or reusing a deleted one, never meets a duplicate key.
        var renamed = edits.Where(edit => edit.OriginalName != null && edit.OriginalName != edit.Profile.Name).ToArray();
        var temporary = renamed.Select((_, index) => "\u0001rename" + index.ToString(CultureInfo.InvariantCulture)).ToArray();
        for (var i = 0; i < renamed.Length; i++) document = Parse(document.RenameMember(document.Profiles!, renamed[i].OriginalName!, temporary[i]));
        for (var i = 0; i < renamed.Length; i++) document = Parse(document.RenameMember(document.Profiles!, temporary[i], renamed[i].Profile.Name));
        foreach (var edit in edits.Where(edit => edit.OriginalName == null))
        {
            var value = edit.CopyOf != null && sources.TryGetValue(edit.CopyOf, out var source) ? source : "{}";
            document = Parse(document.AddMember(document.Profiles!, edit.Profile.Name, value, raw: true));
        }
        foreach (var edit in edits) document = document.Update(edit.Profile);
        if (edits.Count > 0 && document.Profiles!.Members.FirstOrDefault()?.Name != edits[0].Profile.Name)
            document = Parse(document.MoveFirst(document.Profiles!, edits[0].Profile.Name));
        return document.Text;
    }

    /// <summary>Null when <paramref name="after"/> reads back as exactly the profiles <paramref name="edits"/> asked for; otherwise what differs.</summary>
    public static string? Verify(string after, IReadOnlyList<LaunchProfileEdit> edits)
    {
        IReadOnlyList<LaunchProfileData> profiles;
        try
        {
            profiles = Parse(after).ReadProfiles();
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            return "the file is not valid JSON: " + exception.Message;
        }
        static string? Text(string? value) => string.IsNullOrEmpty(value) ? null : value;
        static IEnumerable<KeyValuePair<string, string>> Variables(LaunchProfileData profile) =>
            profile.Environment.Where(pair => pair.Key.Length > 0).GroupBy(pair => pair.Key, StringComparer.Ordinal).Select(group => group.Last()).OrderBy(pair => pair.Key, StringComparer.Ordinal);
        if (profiles.Count != edits.Count) return $"it lists {profiles.Count} profiles instead of {edits.Count}";
        if (edits.Count > 0 && profiles[0].Name != edits[0].Profile.Name) return $"the default profile is {profiles[0].Name} instead of {edits[0].Profile.Name}";
        foreach (var wanted in edits.Select(edit => edit.Profile))
        {
            var read = profiles.FirstOrDefault(profile => profile.Name == wanted.Name);
            if (read == null) return $"the profile {wanted.Name} is missing";
            if (Text(read.CommandName) != Text(wanted.CommandName) || Text(read.ExecutablePath) != Text(wanted.ExecutablePath)
                || Text(read.CommandLineArgs) != Text(wanted.CommandLineArgs) || Text(read.WorkingDirectory) != Text(wanted.WorkingDirectory)
                || !Variables(read).SequenceEqual(Variables(wanted)))
                return $"the profile {wanted.Name} does not read back as intended";
        }
        return null;
    }

    private LaunchSettingsDocument EnsureProfiles()
    {
        if (Profiles != null) return this;
        if (_root.Member("profiles") != null) throw new InvalidOperationException("\"profiles\" in launchSettings.json is not an object. Fix it in the editor first.");
        return Parse(AddMember(_root, "profiles", "{}", raw: true));
    }

    private LaunchSettingsDocument Update(LaunchProfileData profile)
    {
        var document = this;
        Node Profile() => document.Profiles!.Member(profile.Name)!;
        string?[] values = [profile.CommandName, profile.ExecutablePath, profile.CommandLineArgs, profile.WorkingDirectory];
        for (var i = 0; i < EditedKeys.Length; i++)
        {
            var key = EditedKeys[i];
            var value = string.IsNullOrEmpty(values[i]) ? null : values[i];
            var current = Profile().Member(key);
            // A value that reads as what was asked for is left as written: a number, an escape or an object stays as it is.
            if (current?.Scalar is var read && (string.IsNullOrEmpty(read) ? null : read) == value) continue;
            if (value == null) document = Parse(document.RemoveMember(Profile(), key));
            else if (current != null) document = Parse(document.ReplaceValue(current, Encode(value)));
            else document = Parse(document.AddMember(Profile(), key, value, raw: false));
        }
        return document.UpdateEnvironment(profile);
    }

    private LaunchSettingsDocument UpdateEnvironment(LaunchProfileData profile)
    {
        var document = this;
        Node Profile() => document.Profiles!.Member(profile.Name)!;
        var wanted = profile.Environment.Where(pair => pair.Key.Length > 0).GroupBy(pair => pair.Key, StringComparer.Ordinal).Select(group => group.Last()).ToArray();
        var variables = Profile().Member("environmentVariables");
        if (variables == null || variables.Kind != NodeKind.Object)
        {
            if (wanted.Length == 0) return document;
            if (variables != null) document = Parse(document.RemoveMember(Profile(), "environmentVariables"));
            document = Parse(document.AddMember(Profile(), "environmentVariables", "{}", raw: true));
        }
        Node Variables() => Profile().Member("environmentVariables")!;
        var removed = Variables().Members.Select(member => member.Name).Where(name => !wanted.Any(pair => pair.Key == name)).ToArray();
        foreach (var name in removed) document = Parse(document.RemoveMember(Variables(), name));
        foreach (var (name, value) in wanted)
        {
            var current = Variables().Member(name);
            if (current == null) document = Parse(document.AddMember(Variables(), name, value, raw: false));
            // Compared as ReadProfiles reads it, so a value nobody changed keeps its bytes.
            else if ((current.Scalar ?? "") != value) document = Parse(document.ReplaceValue(current, Encode(value)));
        }
        // An emptied list goes away rather than staying as {}.
        if (removed.Length > 0 && wanted.Length == 0 && Variables().Members.Count == 0) document = Parse(document.RemoveMember(Profile(), "environmentVariables"));
        return document;
    }

    private static string Encode(string value) => JsonSerializer.Serialize(value, StringOptions);

    // ------------------------------------------------------------------ Text edits

    private string ReplaceValue(Node value, string json) => Text[..value.Start] + json + Text[value.End..];

    private string RenameMember(Node owner, string name, string newName)
    {
        var member = owner.Members.First(m => m.Name == name);
        return Text[..member.KeyStart] + Encode(newName) + Text[member.KeyEnd..];
    }

    /// <summary>Adds a member after the last one, indented like its siblings. <paramref name="raw"/> values are JSON (re-indented to fit); others are strings.</summary>
    private string AddMember(Node owner, string name, string value, bool raw)
    {
        var ownerIndent = LineIndent(owner.Start);
        var indent = owner.Members.Count > 0 ? LineIndent(owner.Members[0].KeyStart) : ownerIndent + Unit(ownerIndent);
        if (indent.Length <= ownerIndent.Length) indent = ownerIndent + Unit(ownerIndent);
        var json = raw ? Reindent(value, indent) : Encode(value);
        var member = Encode(name) + ": " + json;
        if (owner.Members.Count > 0)
        {
            var last = owner.Members[^1];
            // After the last member's own comma, comment or value, before the closing brace's line.
            var insertAt = owner.End - 1;
            while (insertAt > last.Value.End && char.IsWhiteSpace(Text[insertAt - 1])) insertAt--;
            var text = Text.Insert(insertAt, NewLine + indent + member);
            return last.CommaEnd < 0 ? text.Insert(last.Value.End, ",") : text;
        }
        var inside = Text[(owner.Start + 1)..(owner.End - 1)];
        if (string.IsNullOrWhiteSpace(inside))
            return Text[..(owner.Start + 1)] + NewLine + indent + member + NewLine + ownerIndent + Text[(owner.End - 1)..];
        return Text.Insert(owner.Start + 1, NewLine + indent + member);
    }

    /// <summary>Removes a member with its comma; a member alone on its lines takes those lines with it.</summary>
    private string RemoveMember(Node owner, string name)
    {
        var index = owner.Members.FindIndex(m => m.Name == name);
        if (index < 0) return Text;
        var member = owner.Members[index];
        int start = member.KeyStart, end = member.CommaEnd >= 0 ? member.CommaEnd : member.Value.End;
        var text = Text;
        // The last member's removal leaves its predecessor's comma trailing; that comma goes as well.
        if (member.CommaEnd < 0 && index > 0 && owner.Members[index - 1].CommaEnd is var comma and >= 0)
        {
            text = text.Remove(comma - 1, 1);
            start--;
            end--;
        }
        var lineStart = start;
        while (lineStart > 0 && text[lineStart - 1] is ' ' or '\t') lineStart--;
        var lineEnd = end;
        while (lineEnd < text.Length && text[lineEnd] is ' ' or '\t') lineEnd++;
        if ((lineStart == 0 || text[lineStart - 1] is '\n' or '\r') && (lineEnd == text.Length || text[lineEnd] is '\n' or '\r'))
        {
            start = lineStart;
            end = lineEnd < text.Length && text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n' ? lineEnd + 2 : Math.Min(text.Length, lineEnd + 1);
        }
        return text.Remove(start, end - start);
    }

    private string MoveFirst(Node owner, string name)
    {
        var member = owner.Members.First(m => m.Name == name);
        var memberText = Text[member.KeyStart..member.Value.End];
        var removed = Parse(RemoveMember(owner, name));
        var profiles = removed.Profiles!;
        var first = profiles.Members[0];
        return removed.Text.Insert(first.KeyStart, memberText + "," + removed.NewLine + LineIndent(first.KeyStart, removed.Text));
    }

    private string LineIndent(int position) => LineIndent(position, Text);

    private static string LineIndent(int position, string text)
    {
        var lineStart = position;
        while (lineStart > 0 && text[lineStart - 1] is not ('\n' or '\r')) lineStart--;
        var end = lineStart;
        while (end < text.Length && text[end] is ' ' or '\t') end++;
        return text[lineStart..end];
    }

    private static string Unit(string indent) => indent.Contains('\t') ? "\t" : "  ";

    /// <summary>A JSON value from elsewhere in the file, or new, with its continuation lines moved to <paramref name="indent"/>.</summary>
    private string Reindent(string json, string indent)
    {
        if (json == "{}") return "{" + NewLine + indent + "}";
        var lines = json.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 1) return json;
        // The closing line's indentation is the original member's; every line after the first shifts by the difference.
        var original = lines[^1].Length - lines[^1].TrimStart(' ', '\t').Length;
        var result = new StringBuilder(lines[0]);
        foreach (var line in lines.Skip(1))
        {
            var current = line.Length - line.TrimStart(' ', '\t').Length;
            result.Append(NewLine).Append(indent).Append(' ', Math.Max(0, current - original)).Append(line.TrimStart(' ', '\t'));
        }
        return result.ToString();
    }

    // ------------------------------------------------------------------ Span parser

    private enum NodeKind { Object, Array, String, Number, Literal }

    private sealed record Member(string Name, int KeyStart, int KeyEnd, Node Value, int CommaEnd);

    private sealed class Node(NodeKind kind, int start)
    {
        public NodeKind Kind { get; } = kind;
        public int Start { get; } = start;
        public int End { get; set; }
        public List<Member> Members { get; } = [];
        public string? Scalar { get; set; }
        public Node? Member(string name) => Members.LastOrDefault(member => member.Name == name)?.Value;
    }

    /// <summary>Finds where each value and member is in text that the strict reader has already accepted, comments and trailing commas included.</summary>
    private sealed class Parser(string text)
    {
        private int _position;

        public Node ParseDocument()
        {
            Skip();
            var node = Value();
            Skip();
            return node;
        }

        private Node Value()
        {
            Skip();
            var c = text[_position];
            if (c == '{') return Object();
            if (c == '[') return Array();
            if (c == '"')
            {
                var start = _position;
                var value = String();
                return new(NodeKind.String, start) { End = _position, Scalar = value };
            }
            var begin = _position;
            while (_position < text.Length && (char.IsLetterOrDigit(text[_position]) || text[_position] is '-' or '+' or '.')) _position++;
            var literal = text[begin.._position];
            return new(char.IsLetter(literal[0]) ? NodeKind.Literal : NodeKind.Number, begin) { End = _position, Scalar = literal == "null" ? null : literal };
        }

        private Node Object()
        {
            var node = new Node(NodeKind.Object, _position);
            _position++;
            while (true)
            {
                Skip();
                if (text[_position] == '}')
                {
                    _position++;
                    node.End = _position;
                    return node;
                }
                var keyStart = _position;
                var name = String();
                var keyEnd = _position;
                Skip();
                _position++; // the colon
                var value = Value();
                Skip();
                var commaEnd = -1;
                if (text[_position] == ',')
                {
                    _position++;
                    commaEnd = _position;
                }
                node.Members.Add(new(name, keyStart, keyEnd, value, commaEnd));
            }
        }

        private Node Array()
        {
            var node = new Node(NodeKind.Array, _position);
            _position++;
            while (true)
            {
                Skip();
                if (text[_position] == ']')
                {
                    _position++;
                    node.End = _position;
                    return node;
                }
                Value();
                Skip();
                if (text[_position] == ',') _position++;
            }
        }

        private string String()
        {
            var builder = new StringBuilder();
            _position++;
            while (text[_position] != '"')
            {
                var c = text[_position++];
                if (c != '\\')
                {
                    builder.Append(c);
                    continue;
                }
                var escape = text[_position++];
                builder.Append(escape switch
                {
                    'n' => "\n", 'r' => "\r", 't' => "\t", 'b' => "\b", 'f' => "\f",
                    'u' => ((char)int.Parse(text.AsSpan(_position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString(),
                    _ => escape.ToString(),
                });
                if (escape == 'u') _position += 4;
            }
            _position++;
            return builder.ToString();
        }

        private void Skip()
        {
            while (_position < text.Length)
            {
                if (char.IsWhiteSpace(text[_position])) _position++;
                else if (text[_position] == '/' && _position + 1 < text.Length && text[_position + 1] == '/')
                    while (_position < text.Length && text[_position] is not ('\n' or '\r')) _position++;
                else if (text[_position] == '/' && _position + 1 < text.Length && text[_position + 1] == '*')
                {
                    var end = text.IndexOf("*/", _position + 2, StringComparison.Ordinal);
                    _position = end < 0 ? text.Length : end + 2;
                }
                else break;
            }
        }
    }
}
