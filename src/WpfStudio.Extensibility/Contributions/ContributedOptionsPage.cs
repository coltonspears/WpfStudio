namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// A page of settings that was added to the IDE.
/// </summary>
/// <param name="Id">What identifies it.</param>
/// <param name="Category">The heading it stands below.</param>
/// <param name="Title">Its name.</param>
/// <param name="Owner">The name of the extension it belongs to.</param>
/// <param name="Handler">Does its work.</param>
public sealed record ContributedOptionsPage(string Id, string Category, string Title, string Owner, IOptionsPageHandler Handler);
