using System.Globalization;
using System.Windows.Media;
using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost;

/// <summary>
/// The sample values of one preview. Where the chosen state has something to say about a member (an empty list counts
/// zero, a busy view model is loading), that is its value. Otherwise it is the project's own value for the member, and
/// failing that one of <see cref="DesignSampleValues"/>, chosen from the member's name.
/// </summary>
internal sealed class DesignSampleData
{
    private const int MaximumMembers = 200;
    private const int RecordedValues = 5;
    private const string ErrorSentence = "The server could not be reached. Check the connection and try again.";
    private static readonly string[] BusyNames = ["Loading", "Busy", "Running", "InProgress", "Processing", "Working", "Saving", "Pending"];
    private static readonly string[] ErrorNames = ["Error", "Failed", "Failure", "Faulted", "Fault", "Invalid", "Offline", "Rejected", "Cancelled", "Canceled"];

    private readonly PreviewSampleState _state;
    private readonly int _shift;
    private readonly int? _itemCount;
    private readonly Dictionary<string, IReadOnlyList<string>> _custom = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Recorded> _members = new(StringComparer.Ordinal);
    private readonly List<string> _problems = [];

    private sealed class Recorded(string owner, string name, string type, bool isCustom)
    {
        public SortedDictionary<int, string> Values { get; } = [];
        public PreviewSampleMember ToMember() => new(owner, name, type, [.. Values.Values], isCustom);
    }

    public DesignSampleData(PreviewSampleSettings? settings = null)
    {
        settings ??= new PreviewSampleSettings();
        _state = settings.State;
        // Every table of values has a length that 7 does not divide, so each seed starts all of them somewhere else.
        _shift = Math.Max(0, Math.Min(settings.Seed, PreviewSampleSettings.MaximumSeed)) * 7;
        _itemCount = settings.ItemCount is { } count ? Math.Max(0, Math.Min(count, PreviewSampleSettings.MaximumItemCount)) : null;
        foreach (var value in settings.Values ?? [])
            if (value.Values.Count > 0) _custom[value.Member] = value.Values;
    }

    public PreviewSampleState State => _state;
    /// <summary>Whether the lists of this state have nothing in them, and so nothing is selected either.</summary>
    public bool IsWithoutItems => _itemCount is null ? _state is PreviewSampleState.Empty or PreviewSampleState.Busy : _itemCount == 0;
    /// <summary>The members filled so far, in the order they were first asked for.</summary>
    public IReadOnlyList<PreviewSampleMember> Members => [.. _members.Values.Select(member => member.ToMember())];
    /// <summary>The project's own values that could not be converted to the type of their member.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>How the state is named beside a description of the data, or nothing for the typical one.</summary>
    public string StateText => _state switch
    {
        PreviewSampleState.Empty => " Sample state: empty.",
        PreviewSampleState.Many => " Sample state: many items.",
        PreviewSampleState.LongText => " Sample state: long text.",
        PreviewSampleState.Busy => " Sample state: loading.",
        PreviewSampleState.Error => " Sample state: error.",
        _ => ""
    };

    /// <summary>The number of items of a list <paramref name="depth"/> models deep that ordinarily has <paramref name="typical"/>.</summary>
    public int Items(int typical, int depth)
    {
        if (typical == 0) return 0;
        if (depth == 0 && _itemCount is { } count) return count;
        if (IsWithoutItems) return 0;
        return _state == PreviewSampleState.Many && depth == 0 ? Math.Max(typical, 100) : typical;
    }

    /// <summary>The index a value is chosen by. An identity or a position counts on from the first item whatever the seed.</summary>
    private int Shifted(string[] words, int index) => DesignSampleValues.IsOrdinal(words) ? index : index + _shift;

    public string Text(string member, string? owner, int index)
    {
        string[] words = DesignSampleValues.Words(member);
        // Without an owner this is an item of a list of errors, which says something in every state.
        if (owner is not null && DesignSampleValues.NamesError(words))
            return Record(owner, member, "string", index, _state == PreviewSampleState.Error ? Custom(owner, member, index) ?? ErrorSentence : "");
        if (_state == PreviewSampleState.LongText) return Record(owner, member, "string", index, DesignSampleValues.LongText(DesignSampleValues.Text(member, ModelName(owner), Shifted(words, index)), words, index));
        if (_state == PreviewSampleState.Empty && DesignSampleValues.IsProse(words)) return Record(owner, member, "string", index, "");
        if (_state == PreviewSampleState.Busy && DesignSampleValues.IsStatus(words)) return Record(owner, member, "string", index, "Loading\u2026");
        if (_state == PreviewSampleState.Error && DesignSampleValues.IsStatus(words)) return Record(owner, member, "string", index, "Failed");
        return Record(owner, member, "string", index, Custom(owner, member, index)
            ?? (owner is null && DesignSampleValues.NamesError(words) ? ErrorSentence : DesignSampleValues.Text(member, ModelName(owner), Shifted(words, index))));
    }

    /// <summary>"OrderViewModel" names an order, which is what decides whether its Name is a person's.</summary>
    private static string? ModelName(string? owner)
    {
        foreach (string suffix in new[] { "ViewModel", "Model", "Dto", "Entity", "Record", "Item", "VM" })
            if (owner is not null && owner.Length > suffix.Length && owner.EndsWith(suffix, StringComparison.Ordinal)) return owner.Substring(0, owner.Length - suffix.Length);
        return owner;
    }

    public bool Flag(string member, string? owner, int index)
    {
        bool value = DesignSampleValues.Flag(member, _state) ?? Converted(owner, member, index, typeof(bool)) as bool? ?? DesignSampleValues.Flag(member, index + _shift);
        Record(owner, member, "bool", index, value ? "true" : "false");
        return value;
    }

    public double Number(string member, string? owner, int index, string type)
    {
        string[] words = DesignSampleValues.Words(member);
        double value = DesignSampleValues.Number(words, _state, index)
            ?? Converted(owner, member, index, typeof(double)) as double? ?? DesignSampleValues.Number(member, Shifted(words, index));
        Record(owner, member, type, index, value.ToString("0.####", CultureInfo.InvariantCulture));
        return value;
    }

    public DateTime Date(string member, string? owner, int index, string type)
    {
        var value = Converted(owner, member, index, typeof(DateTime)) as DateTime? ?? DesignSampleValues.Date(member, index + _shift);
        Record(owner, member, type, index, value.ToString("s", CultureInfo.InvariantCulture));
        return value;
    }

    public TimeSpan Duration(string member, string? owner, int index)
    {
        var value = Converted(owner, member, index, typeof(TimeSpan)) as TimeSpan? ?? TimeSpan.FromMinutes(DesignSampleValues.Number(member, index + _shift));
        Record(owner, member, "TimeSpan", index, value.ToString("c", CultureInfo.InvariantCulture));
        return value;
    }

    public object Enum(Type type, string member, string? owner, int index)
    {
        object value = Statement(type) ?? Converted(owner, member, index, type) ?? DesignSampleValues.EnumValue(type, index + _shift);
        Record(owner, member, type.Name, index, value.ToString() ?? "");
        return value;
    }

    /// <summary>The value of an enum that names this state, such as Status.Failed.</summary>
    private object? Statement(Type type)
    {
        string[] wanted = _state switch { PreviewSampleState.Busy => BusyNames, PreviewSampleState.Error => ErrorNames, _ => [] };
        string[] names = wanted.Length == 0 ? [] : System.Enum.GetNames(type);
        return wanted.FirstOrDefault(name => Array.IndexOf(names, name) >= 0) is { } found ? System.Enum.Parse(type, found) : null;
    }

    public Color Color(string member, string? owner, int index)
    {
        var value = Converted(owner, member, index, typeof(Color)) as Color? ?? DesignSampleValues.Color(index + _shift);
        Record(owner, member, "Color", index, value.ToString(CultureInfo.InvariantCulture));
        return value;
    }

    public Brush Brush(string member, string? owner, int index)
    {
        var brush = new SolidColorBrush(Color(member, owner, index));
        brush.Freeze();
        return brush;
    }

    public ImageSource Picture(int index) => DesignSamplePictures.Image(index + _shift);

    /// <summary>The project's own values for a list of simple values, or null when it has none.</summary>
    public IReadOnlyList<object>? List(Type itemType, string member, string? owner)
    {
        if (IsWithoutItems || Values(owner, member) is not { } texts) return null;
        var items = new List<object>();
        foreach (string text in texts)
            if (Convert(text, itemType, Key(owner, member)) is { } value) items.Add(value);
        for (int item = 0; item < items.Count; item++) Record(owner, member, DesignSampleValues.TypeName(itemType) + " list", item, texts[item], custom: true);
        return items.Count == 0 ? null : items;
    }

    /// <summary>The value an untyped sample item answers with where the state or the project has one, or null.</summary>
    public object? Untyped(string member, string? owner, int index, DesignSampleValues.Kind kind) => kind switch
    {
        DesignSampleValues.Kind.Flag => Flag(member, owner, index),
        DesignSampleValues.Kind.Picture => Picture(index),
        DesignSampleValues.Kind.Date => Date(member, owner, index, "DateTime"),
        DesignSampleValues.Kind.Money => (decimal)Number(member, owner, index, "decimal"),
        DesignSampleValues.Kind.Count => (int)Number(member, owner, index, "int"),
        DesignSampleValues.Kind.Number => Number(member, owner, index, "double"),
        _ => null
    };

    private static string Key(string? owner, string member) => string.IsNullOrEmpty(owner) ? member : owner + "." + member;

    private IReadOnlyList<string>? Values(string? owner, string member)
    {
        if (_custom.Count == 0) return null;
        return _custom.TryGetValue(Key(owner, member), out var own) || _custom.TryGetValue(member, out own) ? own : null;
    }

    private string? Custom(string? owner, string member, int index) => Values(owner, member) is { } values ? values[index % values.Count] : null;

    private object? Converted(string? owner, string member, int index, Type type) => Custom(owner, member, index) is { } text ? Convert(text, type, Key(owner, member)) : null;

    private object? Convert(string text, Type type, string key)
    {
        object? value = DesignSampleValues.Parse(text, type);
        if (value is null)
        {
            string problem = $"The sample value '{text}' for {key} is not a {DesignSampleValues.TypeName(type)}, so a generated value is shown.";
            if (_problems.Count < 20 && !_problems.Contains(problem)) _problems.Add(problem);
        }
        return value;
    }

    private string Record(string? owner, string member, string type, int index, string value, bool? custom = null)
    {
        string key = Key(owner, member);
        if (!_members.TryGetValue(key, out var recorded))
        {
            if (_members.Count >= MaximumMembers) return value;
            _members[key] = recorded = new Recorded(owner ?? "", member, type, custom ?? Values(owner, member) is not null);
        }
        if (index < RecordedValues) recorded.Values[index] = value;
        return value;
    }
}
