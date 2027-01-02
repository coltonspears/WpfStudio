namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// A menu that was added to the IDE. Its <see cref="Id"/> is a place of its own that items can be put into.
/// </summary>
/// <param name="Id">What identifies it.</param>
/// <param name="Title">Its text.</param>
/// <param name="Owner">The name of the extension it belongs to.</param>
public sealed record ContributedMenu(string Id, string Title, string Owner);
