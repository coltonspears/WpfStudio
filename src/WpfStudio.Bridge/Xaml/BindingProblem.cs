namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// A binding that doesn't work.
/// </summary>
/// <param name="Origin">Who noticed it.</param>
/// <param name="Explanation">What is wrong, in words for the user.</param>
/// <param name="Source">Where it is written. Null when only the running application knows it.</param>
public sealed record BindingProblem(BindingProblemOrigin Origin, string Explanation, ElementSource? Source)
{
    /// <summary>
    /// The element with the binding, as the running application names it. Empty for the others.
    /// </summary>
    public string Element { get; init; } = "";

    /// <summary>
    /// The bound property. Empty when it isn't known.
    /// </summary>
    public string Property { get; init; } = "";

    /// <summary>
    /// The path it is bound to. Empty when it isn't known.
    /// </summary>
    public string BindingPath { get; init; } = "";
}
