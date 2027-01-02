namespace WpfStudio.Extensions.Registration;

/// <summary>
/// Turns the sections of registration files into what they register.
/// </summary>
public static class RegistrationReader
{
    // Keys that only serve Visual Studio's own start-up or its About box, so leaving them out loses nothing.
    private static readonly string[] Ignored =
        ["InstalledProducts", "RuntimeConfiguration", "MenusMerge", "CLSID", "Languages", "SatelliteDll", "FeatureFlags", "Initialization", "MiniProfiler"];

    /// <summary>
    /// Reads the sections of one registration file.
    /// </summary>
    /// <param name="sections">The file's sections.</param>
    /// <param name="folder">The folder in the package that the file is in, which is what <c>$PackageFolder$</c> stands for.</param>
    public static ExtensionRegistration Read(IReadOnlyList<PkgdefSection> sections, string folder = "")
    {
        var expanded = sections
            .Select(section => Expand(section, folder))
            .ToLookup(section => section.Parts.FirstOrDefault() ?? "", StringComparer.OrdinalIgnoreCase);

        return new ExtensionRegistration
        {
            Packages = [.. WithId(expanded["Packages"]).Select(ReadPackage)],
            AutoLoads = [.. WithId(expanded["AutoLoadPackages"]).SelectMany(ReadAutoLoads)],
            ToolWindows = ReadToolWindows([.. expanded["ToolWindows"]]),
            OptionsPages = [.. expanded["ToolsOptionsPages"].Select(ReadOptionsPage).OfType<OptionsPageRegistration>()],
            Menus =
            [
                .. expanded["Menus"]
                    .SelectMany(section => section.Values)
                    .Select(ReadMenu)
                    .OfType<MenuRegistration>()
            ],
            Services = [.. WithId(expanded["Services"]).Select(item => new ServiceRegistration(item.Id, item.Section.Id("") ?? Guid.Empty, item.Section.Text("Name")))],
            Rules = [.. WithId(expanded["UIContextRules"]).Select(ReadRule)],
            Generators = [.. expanded["Generators"].Select(ReadGenerator).OfType<GeneratorRegistration>()],
            Classes = [.. WithId(expanded["CLSID"]).Select(item => new ClassRegistration(item.Id, item.Section.Text("Class"), AssemblyOf(item.Section)))],
            Snippets = ContentReader.ReadSnippets(expanded["Languages"]),
            Grammars = ContentReader.ReadGrammars(expanded["TextMate"]),
            LanguageFiles = ContentReader.ReadLanguageFiles(expanded["TextMate"]),
            SettingsFiles = ContentReader.ReadSettings(expanded["OpenFolder"]),
            SettingsManifests = ContentReader.ReadManifests(expanded["SettingsManifests"]),
            Themes = ReadThemes([.. expanded["Themes"]]),
            ProbingFolders =
            [
                .. expanded["BindingPaths"]
                    .SelectMany(section => section.Values)
                    .Select(value => value.Name)
                    .Where(name => name.Length > 0)
            ],
            Unread =
            [
                .. expanded
                    .Select(group => group.Key)
                    .Where(key => !IsRead(key) && !Ignored.Contains(key, StringComparer.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase)
            ]
        };
    }

    /// <summary>
    /// Puts what several files register together.
    /// </summary>
    public static ExtensionRegistration Merge(IReadOnlyList<ExtensionRegistration> parts) => new()
    {
        Packages = [.. parts.SelectMany(part => part.Packages).DistinctBy(package => package.Id)],
        AutoLoads = [.. parts.SelectMany(part => part.AutoLoads).Distinct()],
        ToolWindows = [.. parts.SelectMany(part => part.ToolWindows).DistinctBy(window => window.Id)],
        OptionsPages = [.. parts.SelectMany(part => part.OptionsPages).Distinct()],
        Menus = [.. parts.SelectMany(part => part.Menus).Distinct()],
        Services = [.. parts.SelectMany(part => part.Services).DistinctBy(service => service.Id)],
        Rules = [.. parts.SelectMany(part => part.Rules).DistinctBy(rule => rule.Id)],
        Generators = [.. parts.SelectMany(part => part.Generators).Distinct()],
        Classes = [.. parts.SelectMany(part => part.Classes).DistinctBy(type => type.Id)],
        Snippets = [.. parts.SelectMany(part => part.Snippets).Distinct()],
        Grammars = [.. parts.SelectMany(part => part.Grammars).Distinct()],
        LanguageFiles = [.. parts.SelectMany(part => part.LanguageFiles).Distinct()],
        SettingsFiles = [.. parts.SelectMany(part => part.SettingsFiles).Distinct()],
        SettingsManifests = [.. parts.SelectMany(part => part.SettingsManifests).Distinct(StringComparer.OrdinalIgnoreCase)],
        Themes = [.. parts.SelectMany(part => part.Themes).DistinctBy(theme => theme.Id)],
        ProbingFolders = [.. parts.SelectMany(part => part.ProbingFolders).Distinct(StringComparer.OrdinalIgnoreCase)],
        Unread = [.. parts.SelectMany(part => part.Unread).Distinct(StringComparer.OrdinalIgnoreCase)]
    };

    private static bool IsRead(string key) => key.ToLowerInvariant() is
        "packages" or "autoloadpackages" or "toolwindows" or "toolsoptionspages" or "menus" or "services" or "uicontextrules"
        or "generators" or "textmate" or "openfolder" or "settingsmanifests" or "themes" or "bindingpaths" or "automationproperties" or "";

    private static PkgdefSection Expand(PkgdefSection section, string folder) => new(
        section.Path,
        [
            .. section.Values.Select(value => value with
            {
                Name = Expand(value.Name, folder),
                Text = value.Text is null ? null : Expand(value.Text, folder)
            })
        ]);

    private static string Expand(string text, string folder) => text
        .Replace(PkgdefReader.PackageFolder + "\\", folder.Length == 0 ? "" : folder + "/", StringComparison.OrdinalIgnoreCase)
        .Replace(PkgdefReader.PackageFolder, folder, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<IdentifiedSection> WithId(IEnumerable<PkgdefSection> sections)
    {
        foreach (var section in sections)
        {
            if (section.Parts.Count == 2 && Guid.TryParse(section.Parts.Last(), out var id))
            {
                yield return new IdentifiedSection(id, section);
            }
        }
    }

    private static PackageRegistration ReadPackage(IdentifiedSection item) => new(
        item.Id,
        item.Section.Default,
        item.Section.Text("Class"),
        AssemblyOf(item.Section),
        item.Section.Number("AllowsBackgroundLoad") is > 0);

    private static string AssemblyOf(PkgdefSection section) =>
        section.Text("CodeBase") is { Length: > 0 } file ? file.Replace('\\', '/') : section.Text("Assembly");

    // The flag 1 is Visual Studio's SkipWhenUIContextRulesActive.
    private static IEnumerable<AutoLoadRegistration> ReadAutoLoads(IdentifiedSection item)
    {
        foreach (var value in item.Section.Values)
        {
            if (Guid.TryParse(value.Name, out var package))
            {
                yield return new AutoLoadRegistration(item.Id, package, ((value.Number ?? 0) & 1) != 0);
            }
        }
    }

    private static IReadOnlyList<ToolWindowRegistration> ReadToolWindows(IReadOnlyList<PkgdefSection> sections)
    {
        var shownIn = sections
            .Where(section => section.Parts.Count == 3 && section.Parts[2].Equals("Visibility", StringComparison.OrdinalIgnoreCase))
            .ToLookup(section => section.Parts[1], section => section.Values, StringComparer.OrdinalIgnoreCase);

        return
        [
            .. WithId(sections).Select(item => new ToolWindowRegistration(
                item.Id,
                item.Section.Id("") ?? Guid.Empty,
                item.Section.Text("Name"),
                item.Section.Text("Style"),
                item.Section.Id("Window"),
                item.Section.Text("Orientation"),
                item.Section.Number("MultiInstances") is > 0,
                IdsIn(shownIn[item.Section.Parts[1]])))
        ];
    }

    private static IReadOnlyList<Guid> IdsIn(IEnumerable<IReadOnlyList<PkgdefValue>> lists) =>
    [
        .. lists
            .SelectMany(values => values)
            .Select(value => Guid.TryParse(value.Name, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
    ];

    private static OptionsPageRegistration? ReadOptionsPage(PkgdefSection section) =>
        section.Parts.Count >= 3 && section.Id("Page") is { } page && section.Id("Package") is { } package
            ? new OptionsPageRegistration(section.Parts[1], string.Join(" › ", section.Parts.Skip(2)), package, page)
            : null;

    // A menu line reads ", Menus.ctmenu, 1": the library (none in managed packages), the resource and its version.
    private static MenuRegistration? ReadMenu(PkgdefValue value)
    {
        var parts = (value.Text ?? "").Split(',', StringSplitOptions.TrimEntries);

        return Guid.TryParse(value.Name, out var package) && parts.Length >= 2
            ? new MenuRegistration(package, parts[1], parts.Length > 2 && int.TryParse(parts[2], out var version) ? version : 0)
            : null;
    }

    private static UiContextRule ReadRule(IdentifiedSection item)
    {
        var terms = item.Section.Values
            .Where(value => value.Name.Length > 0 && value.Text is not null && !value.Name.Equals("Expression", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(value => value.Name, value => value.Text ?? "", StringComparer.OrdinalIgnoreCase);

        return new UiContextRule(item.Id, item.Section.Default, item.Section.Text("Expression"), terms, (int)(item.Section.Number("Delay") ?? 0));
    }

    private static GeneratorRegistration? ReadGenerator(PkgdefSection section) =>
        section.Parts.Count == 3 && Guid.TryParse(section.Parts[1], out var projectType) && section.Id("CLSID") is { } type
            ? new GeneratorRegistration(section.Parts[2], projectType, type, section.Default)
            : null;

    private static IReadOnlyList<ThemeRegistration> ReadThemes(IReadOnlyList<PkgdefSection> sections)
    {
        var categories = sections
            .Where(section => section.Parts.Count == 3)
            .ToLookup(section => section.Parts[1], StringComparer.OrdinalIgnoreCase);

        return
        [
            .. WithId(sections).Select(item => new ThemeRegistration(
                item.Id,
                item.Section.Text("Name") is { Length: > 0 } name ? name : item.Section.Default,
                categories[item.Section.Parts[1]]
                    .Select(section => new ThemeCategory(section.Parts[2], section.Values.FirstOrDefault(value => value.Bytes is not null)?.Bytes ?? []))
                    .DistinctBy(category => category.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(category => category.Name, category => category.Data, StringComparer.OrdinalIgnoreCase))
                {
                    Base = item.Section.Id("FallbackId") ?? Guid.Empty
                })
        ];
    }

    private sealed record IdentifiedSection(Guid Id, PkgdefSection Section);

    private sealed record ThemeCategory(string Name, byte[] Data);
}
