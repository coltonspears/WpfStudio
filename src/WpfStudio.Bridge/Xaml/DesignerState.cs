namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// What the XAML designer shows.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="IsCurrent">Whether the drawing already has the latest edits.</param>
/// <param name="Status">What the designer says about it.</param>
/// <param name="Picture">The drawing as a PNG file. Empty until there is one.</param>
/// <param name="Elements">Its elements, each after the one around it.</param>
/// <param name="SelectedId">The id of the selected element. Null when none is.</param>
/// <param name="Problems">What went wrong while drawing.</param>
public sealed record DesignerState(
    string Path,
    bool IsCurrent,
    string Status,
    IReadOnlyList<byte> Picture,
    IReadOnlyList<XamlElement> Elements,
    string? SelectedId,
    IReadOnlyList<string> Problems);
