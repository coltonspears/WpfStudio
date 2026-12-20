namespace WpfStudio.Core.Projects.Publish;

/// <summary>
/// A <c>Properties/PublishProfiles/*.pubxml</c> file as read: its name, text and the publish method it uses. Only folder
/// profiles (the file system method) are published here; the others are listed with <see cref="Problem"/> saying why not.
/// </summary>
public sealed record PublishProfileFile(string Name, string Path, string Text, string Method, string? Problem)
{
    public bool IsSupported => Problem is null;
    public string Directory => System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <summary>
/// Reads and writes Visual Studio publish profiles. A profile is an MSBuild file, edited in place through
/// <see cref="ProjectPropertyDocument"/>: only the properties that change are touched, so comments, elements this IDE does
/// not know, the XML declaration and the line endings stay as they were, and the encoding and byte order mark are kept by
/// <see cref="VerifiedFileWriter"/>.
/// </summary>
public static class PublishProfiles
{
    public const string FileSystem = "FileSystem";

    /// <summary>The folder Visual Studio keeps a project's profiles in.</summary>
    public static string FolderOf(string projectDirectory) => Path.Combine(projectDirectory, "Properties", "PublishProfiles");

    public static string PathOf(string projectDirectory, string name) => Path.Combine(FolderOf(projectDirectory), name + ".pubxml");

    /// <summary>The project's profiles in name order; a file that cannot be read is listed with the reason.</summary>
    public static async Task<IReadOnlyList<PublishProfileFile>> ListAsync(string projectDirectory, CancellationToken cancellationToken)
    {
        var folder = FolderOf(projectDirectory);
        if (!Directory.Exists(folder)) return [];
        var profiles = new List<PublishProfileFile>();
        foreach (var path in Directory.GetFiles(folder, "*.pubxml").Order(StringComparer.OrdinalIgnoreCase).Take(200))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            try
            {
                var (text, _, _) = await VerifiedFileWriter.ReadAsync(path, cancellationToken).ConfigureAwait(false);
                profiles.Add(Parse(name, path, text));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                profiles.Add(new(name, path, "", "", "Could not be read: " + exception.Message));
            }
        }
        return profiles;
    }

    public static PublishProfileFile Parse(string name, string path, string text)
    {
        ProjectPropertyDocument document;
        try
        {
            document = ProjectPropertyDocument.Parse(text);
        }
        catch (Exception exception) when (exception is System.Xml.XmlException or InvalidOperationException)
        {
            return new(name, path, text, "", "Not a profile this dialog can read: " + exception.Message);
        }
        var method = Value(document, "PublishProtocol") ?? Value(document, "WebPublishMethod") ?? FileSystem;
        var problem = string.Equals(method, FileSystem, StringComparison.OrdinalIgnoreCase) ? null
            : $"Publishes with {Describe(method)}, which is not supported here. Use Visual Studio for this profile.";
        if (problem is null && !IsValidName(name)) problem = "The file name holds characters dotnet publish cannot take in a profile name. Rename the file.";
        return new(name, path, text, method, problem);
    }

    private static string Describe(string method) => method.ToLowerInvariant() switch
    {
        "clickonce" => "ClickOnce",
        "msdeploy" => "Web Deploy",
        "container" => "a container registry",
        "package" => "a Web Deploy package",
        "zipdeploy" => "Zip Deploy",
        _ => method,
    };

    /// <summary>A name <c>-p:PublishProfile=</c> can carry: letters, digits, spaces, dots, dashes and underscores.</summary>
    public static bool IsValidName(string name) =>
        name.Trim().Length > 0 && name == name.Trim() && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.') && !name.EndsWith('.');

    private static string? Value(ProjectPropertyDocument document, string name) => document.Read(name).Value is { Length: > 0 } value ? value : null;

    private static bool? Flag(ProjectPropertyDocument document, string name) => Value(document, name) is { } value ? string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) : null;

    /// <summary>The profile's settings over the project's own: what <c>dotnet publish -p:PublishProfile=</c> does with no other options.</summary>
    public static PublishSettings Apply(PublishSettings project, PublishProfileFile profile)
    {
        var document = ProjectPropertyDocument.Parse(profile.Text);
        return project with
        {
            Configuration = Value(document, "Configuration") ?? project.Configuration,
            TargetFramework = Value(document, "TargetFramework") ?? project.TargetFramework,
            // An empty RuntimeIdentifier the profile declares is Portable, over a runtime the project declares.
            RuntimeIdentifier = document.ReadDeclared("RuntimeIdentifier") ?? Value(document, "RuntimeIdentifier") ?? project.RuntimeIdentifier,
            SelfContained = Flag(document, "SelfContained") ?? project.SelfContained,
            SingleFile = Flag(document, "PublishSingleFile") ?? project.SingleFile,
            CompressSingleFile = Flag(document, "EnableCompressionInSingleFile") ?? project.CompressSingleFile,
            ReadyToRun = Flag(document, "PublishReadyToRun") ?? project.ReadyToRun,
            Trimmed = Flag(document, "PublishTrimmed") ?? project.Trimmed,
            IncludeNativeLibraries = Flag(document, "IncludeNativeLibrariesForSelfExtract") ?? project.IncludeNativeLibraries,
            DebugSymbols = PublishSettings.SymbolsOf(Value(document, "DebugType")) ?? project.DebugSymbols,
            OutputFolder = Value(document, "PublishDir") ?? Value(document, "PublishUrl") ?? project.OutputFolder,
            DeleteExistingFiles = Flag(document, "DeleteExistingFiles") ?? false,
        };
    }

    /// <summary>
    /// The property values to write for <paramref name="settings"/>: null removes a declaration, and an empty string writes an
    /// empty element (only RuntimeIdentifier, for Portable over a runtime the project declares). A property the profile already
    /// declares is updated; one it does not declare is added only when the value differs from what the project gives without it,
    /// or for a new profile, which says everything as Visual Studio writes it.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Changes(string text, PublishSettings settings, PublishSettings project, bool newProfile = false)
    {
        var document = ProjectPropertyDocument.Parse(text);
        var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
        bool Declared(string name) => document.ReadDeclared(name) is not null;
        void Text(string name, string value, string projectValue)
        {
            if (Declared(name))
            {
                if (document.ReadDeclared(name) != value) changes[name] = value;
            }
            else if (newProfile || !string.Equals(value, projectValue, StringComparison.OrdinalIgnoreCase)) changes[name] = value;
        }
        void Bool(string name, bool value, bool projectValue)
        {
            if (Declared(name))
            {
                if (!string.Equals(document.ReadDeclared(name), value ? "true" : "false", StringComparison.OrdinalIgnoreCase)) changes[name] = value ? "true" : "false";
            }
            else if (newProfile || value != projectValue) changes[name] = value ? "true" : "false";
        }
        Text("Configuration", settings.Configuration, "");
        Text("TargetFramework", settings.TargetFramework, project.TargetFramework);
        if (settings.IsPortable)
        {
            // Without a declaration the project's runtime would apply, so Portable over it is said with an empty value.
            if (project.RuntimeIdentifier.Length > 0)
            {
                if (document.ReadDeclared("RuntimeIdentifier") is not "") changes["RuntimeIdentifier"] = "";
            }
            else if (Declared("RuntimeIdentifier")) changes["RuntimeIdentifier"] = null;
        }
        else Text("RuntimeIdentifier", settings.RuntimeIdentifier, project.RuntimeIdentifier);
        Bool("SelfContained", settings.SelfContained, project.SelfContained);
        Bool("PublishSingleFile", settings.SingleFile, project.SingleFile);
        Bool("PublishReadyToRun", settings.ReadyToRun, project.ReadyToRun);
        // Written only when they mean something, as Visual Studio does: a profile without them gets the project's values.
        if (Declared("EnableCompressionInSingleFile") || settings.CompressSingleFile != project.CompressSingleFile) Bool("EnableCompressionInSingleFile", settings.CompressSingleFile, project.CompressSingleFile);
        if (Declared("IncludeNativeLibrariesForSelfExtract") || settings.IncludeNativeLibraries != project.IncludeNativeLibraries) Bool("IncludeNativeLibrariesForSelfExtract", settings.IncludeNativeLibraries, project.IncludeNativeLibraries);
        if (Declared("PublishTrimmed") || settings.Trimmed != project.Trimmed) Bool("PublishTrimmed", settings.Trimmed, project.Trimmed);
        if (Declared("DebugType") || settings.DebugSymbols != project.DebugSymbols)
        {
            var debugType = PublishSettings.DebugTypeOf(settings.DebugSymbols);
            // full and pdbonly also write a separate file: an old profile that says so is left as it is.
            if (!Declared("DebugType") || PublishSettings.SymbolsOf(document.ReadDeclared("DebugType")) != settings.DebugSymbols) changes["DebugType"] = debugType;
        }
        if (Declared("DeleteExistingFiles") || settings.DeleteExistingFiles) Bool("DeleteExistingFiles", settings.DeleteExistingFiles, false);
        // Older profiles name the folder PublishUrl; that name is kept.
        var folderProperty = !Declared("PublishDir") && Declared("PublishUrl") ? "PublishUrl" : "PublishDir";
        Text(folderProperty, settings.OutputFolder, newProfile ? "" : project.OutputFolder);
        return changes;
    }

    /// <summary>The profile's text with <paramref name="settings"/> written into it; see <see cref="Changes"/>.</summary>
    public static string Write(string text, PublishSettings settings, PublishSettings project, bool newProfile = false) =>
        WithChanges(text, Changes(text, settings, project, newProfile));

    private const string EmptyMarker = "WpfStudio-empty-value-3f9c1e";

    /// <summary>
    /// <see cref="ProjectPropertyDocument.With"/>, which removes a property set to an empty string, with empty strings written as
    /// empty elements instead: the value goes in as a marker, which is then taken out of the one element that holds it.
    /// </summary>
    private static string WithChanges(string text, IReadOnlyDictionary<string, string?> changes)
    {
        var empty = changes.Where(change => change.Value is "").Select(change => change.Key).ToArray();
        if (empty.Length == 0) return ProjectPropertyDocument.Parse(text).With(changes);
        if (text.Contains(EmptyMarker, StringComparison.Ordinal)) throw new InvalidOperationException("The profile holds text this dialog uses while writing it; edit it by hand.");
        var marked = changes.ToDictionary(change => change.Key, change => change.Value is "" ? EmptyMarker : change.Value, StringComparer.Ordinal);
        var result = ProjectPropertyDocument.Parse(text).With(marked);
        var tag = ">" + EmptyMarker + "</";
        if (CountOf(result, tag) != empty.Length) throw new InvalidOperationException("The profile could not be written.");
        return result.Replace(tag, "></", StringComparison.Ordinal);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    /// <summary>A new folder profile as Visual Studio starts one, before the settings are written into it.</summary>
    public static string NewProfileText(string newLine = "\r\n") => string.Join(newLine,
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>",
        "<!--",
        "https://go.microsoft.com/fwlink/?LinkID=208121.",
        "-->",
        "<Project>",
        "  <PropertyGroup>",
        "    <PublishProtocol>FileSystem</PublishProtocol>",
        "    <_TargetId>Folder</_TargetId>",
        "  </PropertyGroup>",
        "</Project>",
        "");

    /// <summary>Writes the settings into the profile at <paramref name="path"/>, creating it when it does not exist; returns the profile as written.</summary>
    public static async Task<PublishProfileFile> SaveAsync(string path, PublishSettings settings, PublishSettings project, CancellationToken cancellationToken)
    {
        var (before, _, exists) = await VerifiedFileWriter.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        var source = exists ? before : NewProfileText();
        var changes = Changes(source, settings, project, newProfile: !exists);
        var after = WithChanges(source, changes);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // A new profile is checked against its starting text; an existing one must still hold the text it was changed from.
        await VerifiedFileWriter.WriteAsync(path, before, after, written => ProjectPropertyDocument.Verify(source, written, changes), cancellationToken).ConfigureAwait(false);
        return Parse(Path.GetFileNameWithoutExtension(path), path, after);
    }
}
