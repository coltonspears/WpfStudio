namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// What stands beside an entry of the list.
/// </summary>
/// <param name="Detail">Directly after its name, such as its parameters.</param>
/// <param name="Description">At the end, such as where it comes from.</param>
internal sealed record EntryDetails(string? Detail, string? Description);
