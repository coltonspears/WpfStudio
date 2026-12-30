namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// One weight of the editor's weight list.
/// </summary>
/// <param name="Weight">The OpenType weight: 400 is regular and 700 bold.</param>
public sealed record FontWeightChoice(int Weight)
{
    /// <summary>
    /// The name fonts give the weight, or its number when it has none.
    /// </summary>
    public string Name => Weight switch
    {
        100 => "Thin",
        200 => "Extra light",
        300 => "Light",
        350 => "Semilight",
        400 => "Regular",
        500 => "Medium",
        600 => "Semibold",
        700 => "Bold",
        800 => "Extra bold",
        900 => "Black",
        950 => "Extra black",
        _   => Weight.ToString(System.Globalization.CultureInfo.CurrentCulture),
    };

    /// <inheritdoc/>
    public override string ToString() => Name;
}
