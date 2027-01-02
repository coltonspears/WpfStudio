using System.Text.RegularExpressions;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// Reads the terms that Visual Studio documents for rules of UI contexts.
/// </summary>
/// <param name="values">What is active.</param>
/// <param name="projects">The projects.</param>
/// <param name="settings">The extensions' settings.</param>
internal sealed class RuleTerms(ContextValues values, IOpenProjects projects, SettingsManager settings) : IRuleTerms
{
    // Conditions of the newer model name values, in whose names the category stands first.
    private const string ValuePrefix = "Context.";

    private ProjectObject? ActiveProject => values.Selected is { } path ? projects.OwnerOf(path) : null;

    /// <inheritdoc/>
    public bool Holds(string term)
    {
        if (Guid.TryParse(term, out var context))
        {
            return UIContext.FromUIContextGuid(context).IsActive;
        }

        if (term.StartsWith(ValuePrefix, StringComparison.Ordinal))
        {
            return HasValue(term[ValuePrefix.Length..]);
        }

        var end = term.IndexOf(':', StringComparison.Ordinal);
        var argument = end < 0 ? "" : term[(end + 1)..].Trim();

        return (end < 0 ? term : term[..end]).Trim().ToUpperInvariant() switch
        {
            "HIERSINGLESELECTIONNAME"         => values.Read("ActiveSelectionFileName").Any(name => Matches(name, argument)),
            "ACTIVEEDITORCONTENTTYPE"         => values.Edited is { } path && ContentKinds.Is(path, argument),
            "ACTIVEPROJECTCAPABILITY"         => HasCapability(ActiveProject, argument),
            "SOLUTIONHASPROJECTCAPABILITY"    => projects.All.Any(project => HasCapability(project, argument)),
            "ACTIVEPROJECTFLAVOR"             => HasKind(ActiveProject, argument),
            "SOLUTIONHASPROJECTFLAVOR"        => projects.All.Any(project => HasKind(project, argument)),
            "ACTIVEPROJECTBUILDPROPERTY"      => HasProperty(ActiveProject, argument),
            "SOLUTIONHASPROJECTBUILDPROPERTY" => projects.All.Any(project => HasProperty(project, argument)),
            "USERSETTINGSSTOREQUERY"          => IsSet(SettingsScope.UserSettings, argument),
            "CONFIGSETTINGSSTOREQUERY"        => IsSet(SettingsScope.Configuration, argument),
            _                                 => false
        };
    }

    private static bool HasCapability(ProjectObject? project, string expression) =>
        project is not null && PackageUtilities.IsCapabilityMatch(ProjectKinds.CapabilitiesOf(project.Project), expression);

    private static bool HasKind(ProjectObject? project, string kind) =>
        project is not null && Guid.TryParse(kind, out var id) && ProjectKinds.AllOf(project.Project).Contains(id);

    private static bool HasProperty(ProjectObject? project, string term)
    {
        var end = term.IndexOf('=', StringComparison.Ordinal);

        return project is not null && end > 0 && project.Read(term[..end].Trim()) is { } value && Matches(value, term[(end + 1)..]);
    }

    private bool HasValue(string term)
    {
        var end = term.IndexOf(':', StringComparison.Ordinal);
        var name = end < 0 ? term : term[..end];

        return end >= 0 && values.Read(name[(name.LastIndexOf('.') + 1)..]).Any(value => Matches(value, term[(end + 1)..]));
    }

    private static bool Matches(string text, string pattern)
    {
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
        }
        catch (Exception error) when (error is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private bool IsSet(SettingsScope scope, string query)
    {
        var end = query.LastIndexOfAny(['\\', '/']);
        if (end <= 0)
        {
            return false;
        }

        var store = settings.GetReadOnlySettingsStore(scope);
        var (folder, name) = (query[..end].Replace('/', '\\'), query[(end + 1)..]);

        return store.CollectionExists(folder) && store.PropertyExists(folder, name) && store.GetInt32(folder, name, defaultValue: 0) != 0;
    }
}
