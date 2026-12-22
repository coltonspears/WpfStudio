using System.Text.RegularExpressions;

namespace WpfStudio.Core.Packages;

/// <summary>
/// The result of a text edit to a project or props file. <paramref name="Found"/> counts the matching items that carry a version, whether
/// they changed, already had it, or were left alone; <paramref name="Skipped"/> says why each one left alone was.
/// </summary>
public sealed record PackageTextEdit(string Text, int Changes, int Found, IReadOnlyList<string> Skipped);

/// <summary>A package an MSBuild file declares, as written: the version text is not evaluated.</summary>
public sealed record DeclaredPackage(string Id, string? Version, string? Condition, bool HasVersionElement);

/// <summary>
/// Minimal text edits to <c>PackageReference</c>, <c>PackageVersion</c> and <c>GlobalPackageReference</c> items. Only the characters of a
/// version value change, or one line is added, so comments, attribute order, quotes, indentation and line endings stay exactly as they
/// were. A version that MSBuild computes (a property, a condition, a range) is never rewritten: the edit names it and leaves it alone.
/// </summary>
public static partial class PackageReferenceText
{
    private static readonly string[] ReferenceItems = ["PackageReference"];
    private static readonly string[] CentralItems = ["PackageVersion", "GlobalPackageReference"];

    /// <summary>Sets the version of a package reference in a project file or Directory.Build.props: its VersionOverride when it has one, else its Version.</summary>
    public static PackageTextEdit SetReferenceVersion(string text, string fileLabel, string packageId, string version) => SetVersion(text, fileLabel, packageId, version, ReferenceItems);

    /// <summary>Sets a central version in Directory.Packages.props.</summary>
    public static PackageTextEdit SetCentralVersion(string text, string fileLabel, string packageId, string version) => SetVersion(text, fileLabel, packageId, version, CentralItems);

    public static bool HasReference(string text, string packageId) => Scan(text).Items.Any(item => ReferenceItems.Contains(item.Name) && !item.IsUpdate && Matches(item, packageId));
    public static bool HasCentralVersion(string text, string packageId) => Scan(text).Items.Any(item => CentralItems.Contains(item.Name) && Matches(item, packageId));

    /// <summary>Every PackageReference the file includes, with its version as written.</summary>
    public static IReadOnlyList<DeclaredPackage> ReadReferences(string text) => Scan(text).Items.Where(item => item.Name == "PackageReference" && !item.IsUpdate && item.Id.Length > 0)
        .Select(item => new DeclaredPackage(item.Id, VersionValue(item)?.Value, item.Condition, item.VersionElement is not null || item.VersionOverrideElement is not null)).ToArray();

    /// <summary>The packages whose PackageReference (Include or Update) sets a version, which central package management refuses (NU1008).</summary>
    public static IReadOnlyList<string> ReferencesWithVersions(string text) =>
        Scan(text).Items.Where(item => item.Name == "PackageReference" && item.Id.Length > 0 && VersionValue(item) is not null).Select(item => item.Id).ToArray();

    /// <summary>Adds <c>&lt;PackageReference Include="id" Version="version" /&gt;</c> (no Version when null, for central management) next to the file's other references.</summary>
    public static string AddReference(string text, string packageId, string? version) =>
        Insert(text, "PackageReference", $"<PackageReference Include=\"{packageId}\"{(version is null ? "" : $" Version=\"{version}\"")} />");

    /// <summary>Adds <c>&lt;PackageVersion Include="id" Version="version" /&gt;</c> next to the file's other central versions.</summary>
    public static string AddCentralVersion(string text, string packageId, string version) =>
        Insert(text, "PackageVersion", $"<PackageVersion Include=\"{packageId}\" Version=\"{version}\" />");

    /// <summary>
    /// Removes the Version attribute of each unconditioned reference to an exact version, for central package management. Anything else
    /// (a property, a range, a condition, a Version element) is skipped and named, since moving it needs a person.
    /// </summary>
    public static PackageTextEdit RemoveReferenceVersions(string text, string fileLabel)
    {
        var scan = Scan(text);
        var skipped = new List<string>();
        var removals = new List<(int Start, int End)>();
        var found = 0;
        foreach (var item in scan.Items.Where(item => item.Name == "PackageReference" && item.Id.Length > 0))
        {
            if (item.IsUpdate)
            {
                if (VersionValue(item) is not null)
                {
                    found++;
                    skipped.Add($"{item.Id} in {fileLabel} sets its version in an Update item; move it by hand.");
                }
                continue;
            }
            if (item.VersionElement is not null || item.VersionOverrideElement is not null || item.Attribute("VersionOverride") is not null)
            {
                found++;
                skipped.Add($"{item.Id} in {fileLabel} sets its version in a child element or VersionOverride; move it by hand.");
                continue;
            }
            if (item.Attribute("Version") is not { } attribute) continue;
            found++;
            if (Refusal(item, attribute.Value, fileLabel) is { } reason)
            {
                skipped.Add(reason);
                continue;
            }
            // The attribute and the white space before it, so `Include="A" Version="1" />` becomes `Include="A" />`.
            var start = attribute.Start;
            while (start > 0 && text[start - 1] is ' ' or '\t') start--;
            removals.Add((start, attribute.End));
        }
        foreach (var (start, end) in removals.OrderByDescending(r => r.Start)) text = text.Remove(start, end - start);
        return new(text, removals.Count, found, skipped);
    }

    private static PackageTextEdit SetVersion(string text, string fileLabel, string packageId, string version, string[] itemNames)
    {
        if (!PackageVersions.IsExact(version)) throw new ArgumentException("Choose an exact package version, for example 8.4.2 or 9.0.0-preview.1.", nameof(version));
        var scan = Scan(text);
        var skipped = new List<string>();
        var replacements = new List<(int Start, int Length)>();
        var found = 0;
        foreach (var item in scan.Items.Where(item => itemNames.Contains(item.Name) && Matches(item, packageId)))
        {
            if (VersionValue(item) is not { } value) continue;
            found++;
            if (Refusal(item, value.Value, fileLabel) is { } reason)
            {
                skipped.Add(reason);
                continue;
            }
            if (value.Value == version) continue;
            replacements.Add((value.ValueStart, value.ValueLength));
        }
        foreach (var (start, length) in replacements.OrderByDescending(r => r.Start)) text = text.Remove(start, length).Insert(start, version);
        return new(text, replacements.Count, found, skipped);
    }

    private static string? Refusal(ScannedItem item, string value, string fileLabel)
    {
        if (PropertyRegex().Match(value) is { Success: true } property)
            return $"{item.Id} in {fileLabel} takes its version from the property $({property.Groups[1].Value}); change that property instead.";
        if (item.Condition is { } condition)
            return $"{item.Id} in {fileLabel} is inside the condition {condition}; change it by hand.";
        if (!PackageVersions.IsExact(value.Trim()))
            return $"{item.Id} in {fileLabel} asks for the version range {value}; change it by hand.";
        return null;
    }

    /// <summary>The value that decides the version: VersionOverride (attribute, then element), then Version (attribute, then element).</summary>
    private static ScannedValue? VersionValue(ScannedItem item) =>
        item.Attribute("VersionOverride") ?? item.VersionOverrideElement ?? item.Attribute("Version") ?? item.VersionElement;

    private static bool Matches(ScannedItem item, string packageId) => item.Id.Trim().Equals(packageId, StringComparison.OrdinalIgnoreCase);

    private static string Insert(string text, string itemName, string element)
    {
        var scan = Scan(text);
        var newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        // After the last item of its kind in an unconditioned group, with that item's indentation.
        var group = scan.Groups.LastOrDefault(g => g.Condition is null && g.Items.Any(item => item.Name == itemName && !item.IsUpdate));
        if (group is not null)
        {
            var last = group.Items.Last(item => item.Name == itemName && !item.IsUpdate);
            return LineIndent(text, last.Start) is { } indent ? text.Insert(last.End, newLine + indent + element) : text.Insert(last.End, element);
        }
        var close = text.LastIndexOf("</Project>", StringComparison.Ordinal);
        if (close < 0) throw new InvalidOperationException("The file has no </Project> to add a package to.");
        if (LineIndent(text, close) is null) return text.Insert(close, "<ItemGroup>" + element + "</ItemGroup>");
        var unit = ChildIndent(text, scan) ?? "  ";
        var lineStart = close - LineIndent(text, close)!.Length;
        // A blank line before the new group when the previous element ends right above, as projects are usually laid out.
        var gap = lineStart >= newLine.Length && text.AsSpan(0, lineStart).TrimEnd(" \t").EndsWith(">" + newLine, StringComparison.Ordinal) ? newLine : "";
        return text.Insert(lineStart, $"{gap}{unit}<ItemGroup>{newLine}{unit}{unit}{element}{newLine}{unit}</ItemGroup>{newLine}");
    }

    /// <summary>The white space between the start of the line and <paramref name="index"/>, or null when the line has other text first.</summary>
    private static string? LineIndent(string text, int index)
    {
        var start = index;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        return start == 0 || text[start - 1] == '\n' ? text[start..index] : null;
    }

    private static string? ChildIndent(string text, ScanResult scan) => scan.Groups.Select(g => LineIndent(text, g.Start)).FirstOrDefault(indent => indent is { Length: > 0 });

    // ------------------------------------------------------------------ scanner

    internal sealed record ScannedValue(string Value, int ValueStart, int ValueLength, int Start, int End);

    internal sealed class ScannedItem(string name, int start)
    {
        public string Name { get; } = name;
        public int Start { get; } = start;
        public int End { get; set; }
        public string Id { get; set; } = "";
        public bool IsUpdate { get; set; }
        public string? Condition { get; set; }
        public Dictionary<string, ScannedValue> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ScannedValue? VersionElement { get; set; }
        public ScannedValue? VersionOverrideElement { get; set; }
        public ScannedValue? Attribute(string name) => Attributes.GetValueOrDefault(name);
    }

    internal sealed class ScannedGroup(int start, string? condition)
    {
        public int Start { get; } = start;
        public string? Condition { get; } = condition;
        public List<ScannedItem> Items { get; } = [];
    }

    internal sealed record ScanResult(IReadOnlyList<ScannedItem> Items, IReadOnlyList<ScannedGroup> Groups);

    private sealed record OpenElement(string Name, string? Condition, ScannedItem? Item, ScannedGroup? Group);

    /// <summary>
    /// A forgiving reader of the MSBuild elements that matter here, with the position of every value. It skips comments, CDATA and
    /// processing instructions, and notes the condition of each item, inherited from its ItemGroup, When or Otherwise.
    /// </summary>
    internal static ScanResult Scan(string text)
    {
        var items = new List<ScannedItem>();
        var groups = new List<ScannedGroup>();
        var stack = new List<OpenElement>();
        var i = 0;
        while ((i = text.IndexOf('<', i)) >= 0)
        {
            if (Skip(text, ref i, "<!--", "-->") || Skip(text, ref i, "<![CDATA[", "]]>") || Skip(text, ref i, "<?", "?>") || Skip(text, ref i, "<!", ">")) continue;
            if (i + 1 < text.Length && text[i + 1] == '/')
            {
                var nameEnd = NameEnd(text, i + 2);
                var name = text[(i + 2)..nameEnd];
                var close = text.IndexOf('>', nameEnd);
                if (close < 0) break;
                var index = stack.FindLastIndex(e => e.Name == name);
                if (index >= 0)
                {
                    if (stack[index].Item is { } closed) closed.End = close + 1;
                    stack.RemoveRange(index, stack.Count - index);
                }
                i = close + 1;
                continue;
            }
            var tagStart = i;
            var end = NameEnd(text, i + 1);
            var element = text[(i + 1)..end];
            if (element.Length == 0)
            {
                i++;
                continue;
            }
            // Metadata names are case-insensitive in MSBuild, so version="1.0" is a version too.
            var attributes = new Dictionary<string, ScannedValue>(StringComparer.OrdinalIgnoreCase);
            var p = end;
            var selfClosing = false;
            while (p < text.Length)
            {
                while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
                if (p >= text.Length) break;
                if (text[p] == '>')
                {
                    p++;
                    break;
                }
                if (text[p] == '/' && p + 1 < text.Length && text[p + 1] == '>')
                {
                    selfClosing = true;
                    p += 2;
                    break;
                }
                var attributeStart = p;
                var attributeEnd = NameEnd(text, p);
                if (attributeEnd == p)
                {
                    p++;
                    continue;
                }
                var attributeName = text[p..attributeEnd];
                p = attributeEnd;
                while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
                if (p >= text.Length || text[p] != '=') continue;
                p++;
                while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
                if (p >= text.Length || text[p] is not ('"' or '\'')) continue;
                var quote = text[p];
                var valueEnd = text.IndexOf(quote, p + 1);
                if (valueEnd < 0)
                {
                    p = text.Length;
                    break;
                }
                attributes.TryAdd(attributeName, new(text[(p + 1)..valueEnd], p + 1, valueEnd - p - 1, attributeStart, valueEnd + 1));
                p = valueEnd + 1;
            }
            i = p;
            var parent = stack.Count > 0 ? stack[^1] : null;
            var ownCondition = attributes.GetValueOrDefault("Condition")?.Value;
            var inherited = stack.LastOrDefault(e => e.Condition is not null)?.Condition;
            var condition = ownCondition is not null ? $"Condition=\"{ownCondition}\"" : element == "Otherwise" ? "Otherwise" : null;
            ScannedItem? item = null;
            ScannedGroup? group = null;
            if (element == "ItemGroup")
            {
                group = new ScannedGroup(tagStart, condition ?? inherited);
                groups.Add(group);
            }
            else if (parent?.Group is { } owner && (element == "PackageReference" || CentralItems.Contains(element)))
            {
                item = new ScannedItem(element, tagStart) { End = i, Condition = condition ?? inherited };
                foreach (var pair in attributes) item.Attributes[pair.Key] = pair.Value;
                var include = attributes.GetValueOrDefault("Include");
                item.IsUpdate = include is null && attributes.ContainsKey("Update");
                item.Id = (include ?? attributes.GetValueOrDefault("Update"))?.Value ?? "";
                items.Add(item);
                owner.Items.Add(item);
            }
            else if (parent?.Item is { } owningItem && !selfClosing
                && (element.Equals("Version", StringComparison.OrdinalIgnoreCase) || element.Equals("VersionOverride", StringComparison.OrdinalIgnoreCase)))
            {
                var valueEnd = text.IndexOf('<', i);
                if (valueEnd >= 0)
                {
                    var raw = text[i..valueEnd];
                    var leading = raw.Length - raw.TrimStart().Length;
                    var value = new ScannedValue(raw.Trim(), i + leading, raw.Trim().Length, tagStart, valueEnd);
                    if (element.Equals("Version", StringComparison.OrdinalIgnoreCase)) owningItem.VersionElement = value; else owningItem.VersionOverrideElement = value;
                }
                // A conditioned version element makes the whole reference conditional: refuse it like a condition on the item.
                owningItem.Condition ??= condition;
            }
            if (!selfClosing) stack.Add(new(element, condition, item, group));
        }
        return new(items, groups);
    }

    private static bool Skip(string text, ref int index, string open, string close)
    {
        if (string.CompareOrdinal(text, index, open, 0, open.Length) != 0) return false;
        var end = text.IndexOf(close, index + open.Length, StringComparison.Ordinal);
        index = end < 0 ? text.Length : end + close.Length;
        return true;
    }

    private static int NameEnd(string text, int start)
    {
        var p = start;
        while (p < text.Length && (char.IsLetterOrDigit(text[p]) || text[p] is '_' or '-' or '.' or ':')) p++;
        return p;
    }

    [GeneratedRegex(@"\$\(([^)]+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex PropertyRegex();
}
