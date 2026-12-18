namespace WpfStudio.Inspection.Protocol;

/// <summary>
/// Asks the agent for a snapshot of the data an observed element is bound to: its DataContext, read as a bounded tree of
/// values. The agent clamps the limits; the defaults are what the review in the IDE asks for.
/// </summary>
public sealed record LiveDataCaptureRequest(long Revision, string NodeId, int MaximumDepth = LiveDataCaptureRequest.DefaultDepth,
    int MaximumItems = LiveDataCaptureRequest.DefaultItems)
{
    public const int DefaultDepth = 4;
    public const int DefaultItems = 20;
    /// <summary>A longer text is cut to this many characters.</summary>
    public const int MaximumTextLength = 2000;
}

/// <summary>What a <see cref="LiveDataValue"/> holds.</summary>
public static class LiveDataKinds
{
    public const string Null = "Null";
    /// <summary>A value written as text: a string, number, flag, enumeration member, date, colour or solid brush.</summary>
    public const string Value = "Value";
    /// <summary>An object of the application's own types, read through its public properties.</summary>
    public const string Object = "Object";
    /// <summary>A collection with a count, read up to the item limit.</summary>
    public const string List = "List";
    /// <summary>Not read, and <see cref="LiveDataValue.Note"/> says why: a cycle, a limit, a getter that threw, a kind never read.</summary>
    public const string Omitted = "Omitted";
}

/// <summary>
/// One value of a captured data tree. <paramref name="Type"/> is the runtime type's full name and <paramref name="Assembly"/>
/// its assembly's simple name. For an object, <paramref name="CanConstruct"/> says that it is public, not nested or generic, and
/// has a public parameterless constructor. For a list, <paramref name="Count"/> is the real number of items, of which at most the
/// item limit are in <paramref name="Items"/>, and <paramref name="CanAdd"/> says that items can be added to it as it stands.
/// </summary>
public sealed record LiveDataValue(string Kind, string? Type = null, string? Assembly = null, string? Text = null,
    IReadOnlyList<LiveDataMember>? Members = null, IReadOnlyList<LiveDataValue>? Items = null, int? Count = null,
    bool CanConstruct = false, bool CanAdd = false, bool IsEnum = false, string? Note = null)
{
    public static LiveDataValue NullValue { get; } = new(LiveDataKinds.Null);
    public static LiveDataValue Omitted(string note) => new(LiveDataKinds.Omitted, Note: note);
}

/// <summary>
/// A public property of a captured object. <paramref name="CanWrite"/> says it has a public setter. A
/// <paramref name="Redacted"/> property's name looks like it holds a secret: its getter was not called and its value is empty.
/// <paramref name="TextLosesType"/> says the declared type (<c>object</c>, <c>ValueType</c>, <c>Enum</c> or an interface) would
/// read the value's text back as something else, so a file must name the value's own type.
/// </summary>
public sealed record LiveDataMember(string Name, string DeclaredType, bool CanWrite, LiveDataValue Value, bool Redacted = false, bool TextLosesType = false);

/// <summary>
/// The captured DataContext of an element. <paramref name="Truncated"/> says a limit stopped the walk somewhere (each such
/// place is an omitted value). <paramref name="ViewTypes"/> are the application's own element types between the element and
/// the one its DataContext comes from, innermost first: the IDE looks for the XAML file of each to choose the view to wire.
/// </summary>
public sealed record LiveDataCaptureResult(LiveDataCaptureRequest Request, bool Available, LiveDataValue? Root = null, string? Status = null,
    bool Truncated = false, string? OwnerType = null, IReadOnlyList<string>? ViewTypes = null, IReadOnlyList<string>? Redacted = null);
