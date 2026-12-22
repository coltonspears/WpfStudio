using System.Xml.Linq;

namespace WpfStudio.Core.Projects.UserSecrets;

/// <summary>How the project can read user secrets at run time, for information: this feature never adds a package.</summary>
public enum UserSecretsPackageUse
{
    /// <summary>The project references Microsoft.Extensions.Configuration.UserSecrets itself.</summary>
    Direct,
    /// <summary>A package or SDK the project references brings it in (the generic host, ASP.NET Core).</summary>
    Indirect,
    /// <summary>Nothing the project or its restored packages reference includes it.</summary>
    Missing,
}

/// <summary>The project's UserSecretsId as the project file and Directory.Build.props declare it, and how it can read the secrets.</summary>
public sealed record UserSecretsProjectInfo(string? Id, PropertySource Source, UserSecretsPackageUse PackageUse, string PackageNote);

/// <summary>Reads a project's UserSecretsId and plans the edit that gives it one, through <see cref="ProjectPropertyDocument"/>.</summary>
public static class UserSecretsProjectFile
{
    public const string PropertyName = "UserSecretsId";
    public const string PackageName = "Microsoft.Extensions.Configuration.UserSecrets";
    private static readonly string[] HostPackages = ["Microsoft.Extensions.Hosting", "Microsoft.AspNetCore.App"];

    /// <param name="assetsText">The restored project.assets.json, when there is one: it lists every package the project uses, indirect ones included.</param>
    public static UserSecretsProjectInfo Read(ProjectPropertyDocument document, string? assetsText)
    {
        var value = document.Read(PropertyName);
        var id = string.IsNullOrWhiteSpace(value.Value) ? null : value.Value.Trim();
        var (use, note) = FindPackage(document.Text, assetsText);
        return new(id, value.Source, use, note);
    }

    /// <summary>Whether the project can load user secrets, judged from its package references, its SDK and its restored packages.</summary>
    public static (UserSecretsPackageUse Use, string Note) FindPackage(string projectText, string? assetsText)
    {
        XElement? root = null;
        try
        {
            root = XDocument.Parse(projectText.TrimStart('\uFEFF')).Root;
        }
        catch (System.Xml.XmlException) { }
        var references = root?.Descendants().Where(e => e.Name.LocalName is "PackageReference" or "FrameworkReference")
            .Select(e => ((string?)e.Attribute("Include") ?? (string?)e.Attribute("Update") ?? "").Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        if (references.Contains(PackageName)) return (UserSecretsPackageUse.Direct, $"The project references {PackageName}, so the program can read these secrets.");
        var sdk = (string?)root?.Attribute("Sdk") ?? "";
        if (sdk.Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase) || sdk.Contains("Microsoft.NET.Sdk.Worker", StringComparison.OrdinalIgnoreCase))
            return (UserSecretsPackageUse.Indirect, $"The project's SDK ({sdk}) includes {PackageName}; the default host reads these secrets in the Development environment.");
        if (HostPackages.FirstOrDefault(references.Contains) is { } host)
            return (UserSecretsPackageUse.Indirect, $"{host} brings in {PackageName}; Host.CreateDefaultBuilder reads these secrets in the Development environment.");
        if (assetsText?.Contains("\"" + PackageName + "/", StringComparison.OrdinalIgnoreCase) == true)
            return (UserSecretsPackageUse.Indirect, $"A package the project references brings in {PackageName}.");
        return (UserSecretsPackageUse.Missing,
            $"The project does not reference {PackageName}. To read these secrets, add that package (or Microsoft.Extensions.Hosting) and call AddUserSecrets; nothing is added for you.");
    }

    /// <summary>
    /// The project text with a UserSecretsId added, the rest unchanged, and checked to read back as intended. Throws with the
    /// reason when the project cannot take one here (it already declares one under a condition, or the edit would change more).
    /// </summary>
    public static string PlanEnable(ProjectPropertyDocument document, string id)
    {
        if (UserSecretsLocation.CheckId(id) is { } problem) throw new InvalidOperationException(problem);
        var current = document.Read(PropertyName);
        if (current.Source != PropertySource.NotSet) throw new InvalidOperationException("The project already has a UserSecretsId.");
        var after = document.Set(PropertyName, id);
        var changes = new Dictionary<string, string?> { [PropertyName] = id };
        if (ProjectPropertyDocument.Verify(document.Text, after, changes) is { } failure)
            throw new InvalidOperationException("The project file was not changed, because " + char.ToLowerInvariant(failure[0]) + failure[1..]);
        return after;
    }

    /// <summary>A new id in the form Visual Studio and dotnet user-secrets init use.</summary>
    public static string NewId() => Guid.NewGuid().ToString("D");
}
