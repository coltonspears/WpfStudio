namespace WpfStudio.Contracts;

/// <summary>The situation the generated sample data of a preview stands for.</summary>
public enum PreviewSampleState
{
    /// <summary>A few items with ordinary values.</summary>
    Typical,
    /// <summary>Nothing to show yet: lists without items, counts of zero, nothing selected.</summary>
    Empty,
    /// <summary>A long list, which shows scrolling and how the layout holds up.</summary>
    Many,
    /// <summary>Long names and large numbers, which show wrapping and trimming.</summary>
    LongText,
    /// <summary>Loading: the busy flags are set and the data is not there yet.</summary>
    Busy,
    /// <summary>Something failed: the error flags are set and the error members say so.</summary>
    Error
}

/// <summary>
/// Values of the user's own for one member of the sample data. <paramref name="Member"/> is "Property", or
/// "Type.Property" for that type alone. The first item of a list gets the first value, the second the second, and so on
/// round the list again. The text is converted to the member's type.
/// </summary>
public sealed record PreviewSampleValue(string Member, IReadOnlyList<string> Values);

/// <summary>
/// How a preview generates its sample data. <paramref name="Seed"/> picks other values of the same kind,
/// <paramref name="ItemCount"/> replaces the number of items the state gives a list, and <paramref name="Values"/> are
/// used in place of generated ones. Data that a scenario or a design data file supplies is not generated, and is left alone.
/// </summary>
public sealed record PreviewSampleSettings(PreviewSampleState State = PreviewSampleState.Typical, int Seed = 0, int? ItemCount = null,
    IReadOnlyList<PreviewSampleValue>? Values = null)
{
    public const int MaximumItemCount = 500;
    public const int MaximumSeed = 9999;
}

/// <summary>One member the sample data filled: its type as C# writes it, and the first values it was given.</summary>
public sealed record PreviewSampleMember(string Owner, string Name, string Type, IReadOnlyList<string> Values, bool IsCustom)
{
    /// <summary>The member as <see cref="PreviewSampleValue.Member"/> names it.</summary>
    public string Key => Owner.Length == 0 ? Name : Owner + "." + Name;
}
