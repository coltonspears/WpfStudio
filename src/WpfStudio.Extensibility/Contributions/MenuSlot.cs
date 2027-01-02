namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Where in a menu an item goes. Items of one group stand together, with a line between groups.
/// </summary>
/// <param name="Place">One of <see cref="MenuPlaces"/>, or the id of a <see cref="ContributedMenu"/>.</param>
/// <param name="Group">What identifies the group.</param>
/// <param name="GroupOrder">The group's position among the groups.</param>
/// <param name="Order">The item's position in the group.</param>
public sealed record MenuSlot(string Place, string Group, int GroupOrder, int Order);
