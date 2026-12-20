using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Wpf;

/// <summary>Removing a package reference, for Tools > Project dependencies. Project references are removed with <see cref="RemoveItems"/>.</summary>
public sealed partial class ProjectFileEditor
{
    /// <summary>
    /// Removes the PackageReference items that include <paramref name="packageId"/> (ids ignore case, as NuGet's do), and an item
    /// group left empty. A central PackageVersion is left alone: other projects may use it. Null when this file includes no such
    /// item, as when the reference comes from an imported file such as Directory.Build.props.
    /// </summary>
    public FileChange? RemoveDependencyPackageReference(string packageId)
    {
        var changed = false;
        foreach (var item in Items().Where(item => item.Name.LocalName == "PackageReference" && item.Attribute("Include") is not null).ToArray())
        {
            var include = item.Attribute("Include")!;
            var parts = Parts(include.Value).ToArray();
            var kept = parts.Where(part => !part.Equals(packageId, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (kept.Length == parts.Length) continue;
            changed = true;
            if (kept.Length > 0)
            {
                include.Value = string.Join(';', kept);
                continue;
            }
            var group = item.Parent!;
            RemoveWithIndent(item);
            if (!group.HasElements) RemoveWithIndent(group);
        }
        return changed ? Change($"Remove the {packageId} package reference") : null;
    }
}
