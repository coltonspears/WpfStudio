using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Packages;

/// <summary>
/// The menu table of a package class.
/// </summary>
/// <param name="Package">The package's GUID.</param>
/// <param name="Table">Its menus, commands and keys.</param>
public sealed record PackageMenus(Guid Package, CommandTable Table);
