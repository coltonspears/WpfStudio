using System.Globalization;
using System.Runtime.CompilerServices;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Text.XamlColours;

/// <summary>
/// One definition of a colour resource: a <c>SolidColorBrush</c> or <c>Color</c> with a key. <see cref="Colour"/> is known when the value
/// is a literal, or a reference to another colour resource whose value is (one level of indirection, as most themes use).
/// </summary>
public sealed record XamlColourDefinition(string Key, string Path, int Line, int KeyStart, string Kind, XamlColour? Colour, string? Via = null)
{
    public bool IsColor => Kind == "Color";
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>What a resource key resolves to: its colour definitions, the one that gives the swatch its colour first.</summary>
public sealed record XamlColourResolution(string Key, IReadOnlyList<XamlColourDefinition> Definitions)
{
    public XamlColour? Colour => Definitions.FirstOrDefault(definition => definition.Colour is not null)?.Colour;

    /// <summary>For a tooltip: the key and, when it has several definitions that differ, each with its file ("Dark.xaml #1E1E1E · Light.xaml #FFFFFF").</summary>
    public string Describe()
    {
        var known = Definitions.Where(definition => definition.Colour is not null).ToList();
        if (known.Count == 0) return Key;
        if (known.Select(definition => definition.Colour).Distinct().Count() == 1)
            return $"{Key} · {known[0].Colour!.Value.Describe()} · {string.Join(", ", known.Select(definition => definition.FileName).Distinct(StringComparer.OrdinalIgnoreCase))}";
        return Key + "\n" + string.Join(" · ", known.Select(definition => $"{definition.FileName} {definition.Colour!.Value.Describe()}"));
    }
}

/// <summary>A colour used in the project: how often, and the keys of the resources that hold it.</summary>
public sealed record XamlColourUse(XamlColour Colour, int Uses, IReadOnlyList<string> Keys);

/// <summary>
/// The colour resources of the IDE's XAML resource index, read once per index from the text it was built from. The index already knows
/// every keyed resource and where its key is; this reads the element around each key to find the colours.
/// </summary>
public sealed class XamlColourResources
{
    private static readonly ConditionalWeakTable<WpfIndexSnapshot, XamlColourResources> Cache = new();
    private readonly Dictionary<string, List<XamlColourDefinition>> _byKey = new(StringComparer.Ordinal);
    private readonly WpfIndexSnapshot _index;
    private IReadOnlyList<XamlColourUse>? _projectColours;

    private XamlColourResources(WpfIndexSnapshot index, CancellationToken token)
    {
        _index = index;
        var pending = new List<(XamlColourDefinition Definition, string Key, double Opacity)>();
        foreach (var declaration in index.Resources)
        {
            token.ThrowIfCancellationRequested();
            if (!index.Texts.TryGetValue(declaration.Path, out var text) || declaration.ValueStart <= 0 || declaration.ValueStart > text.Length) continue;
            int open = text.LastIndexOf('<', declaration.ValueStart - 1);
            if (open < 0) continue;
            var tag = XamlColourValueSites.ReadTag(text, open);
            string kind = XamlValueSite.Local(tag.Name);
            if (kind is not ("SolidColorBrush" or "Color")) continue;
            string? value = null;
            if (kind == "Color" && !tag.SelfClosing && tag.End < text.Length)
            {
                int close = text.IndexOf('<', tag.End);
                value = text[tag.End..(close < 0 ? text.Length : close)];
            }
            else if (kind == "SolidColorBrush" && Attribute(text, tag, "Color") is { } color) value = color;
            if (value is null) continue;
            double opacity = kind == "SolidColorBrush" && Attribute(text, tag, "Opacity") is { } written
                && double.TryParse(written, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed) ? Math.Clamp(parsed, 0, 1) : 1;
            var definition = new XamlColourDefinition(declaration.Key, declaration.Path, declaration.Line, declaration.ValueStart, kind, null);
            if (XamlColourFormat.TryParse(value, out var literal)) definition = definition with { Colour = WithOpacity(literal.Colour, opacity) };
            else if (XamlColourScanner.ResourceReference(value.Trim()) is { } reference)
            {
                string via = reference.Key;
                definition = definition with { Via = via };
                pending.Add((definition, via, opacity));
            }
            Add(definition);
        }
        // One level of indirection: a brush whose Color names a colour resource with a literal value.
        foreach (var (definition, via, opacity) in pending)
        {
            if (!_byKey.TryGetValue(via, out var targets)) continue;
            var target = targets.Where(candidate => candidate.Via is null && candidate.Colour is not null)
                .OrderBy(candidate => string.Equals(candidate.Path, definition.Path, StringComparison.OrdinalIgnoreCase) ? 0 : 1).FirstOrDefault();
            if (target is null) continue;
            var list = _byKey[definition.Key];
            list[list.IndexOf(definition)] = definition with { Colour = WithOpacity(target.Colour!.Value, opacity) };
        }
    }

    private static XamlColour WithOpacity(XamlColour colour, double opacity) =>
        opacity >= 1 ? colour : colour with { A = (byte)Math.Round(colour.A * opacity, MidpointRounding.AwayFromZero) };

    private static string? Attribute(string text, XamlColourValueSites.XamlColourTag tag, string name)
    {
        foreach (var (attribute, start, length) in tag.Attributes)
            if (attribute == name) return text.Substring(start, length);
        return null;
    }

    private void Add(XamlColourDefinition definition)
    {
        if (!_byKey.TryGetValue(definition.Key, out var list)) _byKey[definition.Key] = list = [];
        list.Add(definition);
    }

    /// <summary>The colour resources of <paramref name="index"/>, read once per index. Call it off the UI thread: the first call reads every keyed element.</summary>
    public static XamlColourResources For(WpfIndexSnapshot index, CancellationToken token = default)
    {
        if (Cache.TryGetValue(index, out var known)) return known;
        var built = new XamlColourResources(index, token);
        return Cache.GetValue(index, _ => built);
    }

    public bool IsEmpty => _byKey.Count == 0;

    /// <summary>The colour definitions of <paramref name="key"/>; those in <paramref name="currentPath"/> first, then in the index's order.</summary>
    public XamlColourResolution? Resolve(string key, string? currentPath = null)
    {
        if (!_byKey.TryGetValue(key, out var definitions)) return null;
        var ordered = currentPath is null ? definitions
            : [.. definitions.OrderBy(definition => string.Equals(definition.Path, currentPath, StringComparison.OrdinalIgnoreCase) ? 0 : 1)];
        return new(key, ordered);
    }

    /// <summary>
    /// The keys whose first definition has <paramref name="colour"/>, of the kind the property takes (a <c>Color</c> resource for a colour
    /// property, a brush otherwise), most used first.
    /// </summary>
    public IReadOnlyList<string> KeysWith(XamlColour colour, bool colorTyped, string? currentPath = null) =>
        KeysByColour(colorTyped, currentPath).TryGetValue(colour, out var keys) ? keys : [];

    /// <summary>
    /// For each colour, the keys whose first definition has it, of one kind, most used first. A picker reads this once when it opens,
    /// so that following the colour as it is dragged is a lookup.
    /// </summary>
    public IReadOnlyDictionary<XamlColour, IReadOnlyList<string>> KeysByColour(bool colorTyped, string? currentPath = null) =>
        _byKey.Keys.Select(key => Resolve(key, currentPath)!)
            .Where(resolution => resolution.Definitions[0].IsColor == colorTyped && resolution.Definitions[0].Colour is not null && XamlColourScanner.IsWritableKey(resolution.Key))
            .GroupBy(resolution => resolution.Definitions[0].Colour!.Value)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.Select(resolution => resolution.Key)
                .OrderByDescending(key => UsageCounts.GetValueOrDefault(key)).ThenBy(key => key, StringComparer.Ordinal)]);

    private Dictionary<string, int> UsageCounts => _usageCounts ??=
        _index.Usages.GroupBy(usage => usage.Key, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
    private Dictionary<string, int>? _usageCounts;

    /// <summary>
    /// The distinct colours of the project: literals in its XAML and the colours of its resources, most used first, each with the keys
    /// that hold it. Read once per index; call it off the UI thread.
    /// </summary>
    public IReadOnlyList<XamlColourUse> ProjectColours(int maximum = 24, CancellationToken token = default)
    {
        if (_projectColours is { } known) return known.Take(maximum).ToList();
        var uses = new Dictionary<XamlColour, (int Uses, SortedSet<string> Keys)>();
        void Count(XamlColour colour, int count, string? key)
        {
            (int Uses, SortedSet<string> Keys) entry = uses.TryGetValue(colour, out var found) ? found : (0, new SortedSet<string>(StringComparer.Ordinal));
            if (key is not null) entry.Keys.Add(key);
            uses[colour] = (entry.Uses + count, entry.Keys);
        }
        foreach (var (path, text) in _index.Texts)
        {
            token.ThrowIfCancellationRequested();
            if (!path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var found in XamlColourScanner.Scan(text, 0, text.Length, token))
                if (found.Literal is { } literal) Count(literal.Colour, 1, null);
        }
        foreach (var (key, definitions) in _byKey)
            if (definitions.FirstOrDefault(definition => definition.Colour is not null)?.Colour is { } colour)
                Count(colour, UsageCounts.GetValueOrDefault(key), key);
        var ordered = uses.OrderByDescending(pair => pair.Value.Uses).ThenBy(pair => pair.Key.ToHex8(), StringComparer.Ordinal)
            .Select(pair => new XamlColourUse(pair.Key, pair.Value.Uses, [.. pair.Value.Keys])).ToList();
        _projectColours = ordered;
        return ordered.Take(maximum).ToList();
    }
}
