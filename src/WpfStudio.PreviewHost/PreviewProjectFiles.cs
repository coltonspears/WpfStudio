using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Wpf.PropertyEditing;

namespace WpfStudio.PreviewHost;

/// <summary>
/// Where a source preview finds what markup names by a relative or rooted address. The project's build answers, as it does at run
/// time. A file the build does not have, or that was saved after it, is read from the project folder instead, so an edited theme
/// or a new picture shows before the next build. Dispatcher-owned.
/// </summary>
internal sealed class PreviewProjectFiles
{
    private const string ApplicationRoot = "pack://application:,,,/";
    private const string Component = ";component/";
    private const long MaximumDictionaryLength = 2_000_000;
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlLanguage = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly HashSet<string> Pictures = new([".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".tif", ".tiff", ".wdp"], StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (DateTime Written, long Length, DictionaryScan Scan)> Scans = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly Assembly _assembly;
    private readonly string _name;
    private readonly string _directory;
    private readonly DateTime _built;

    /// <param name="Sources">The addresses of the dictionaries it merges.</param>
    /// <param name="IsLoose">Whether WPF can load the file as it stands: no code-behind, no x:Shared, no type of the project's named without its assembly, and no address rooted in the application.</param>
    private sealed record DictionaryScan(IReadOnlyList<string> Sources, bool IsLoose);

    private PreviewProjectFiles(string directory, Assembly assembly)
    {
        _assembly = assembly;
        _name = assembly.GetName().Name ?? "";
        _directory = directory.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        // The staged copy keeps the build's own time. Without a file there is nothing to be newer than.
        _built = assembly.Location is { Length: > 0 } location ? File.GetLastWriteTimeUtc(location) : DateTime.MaxValue;
    }

    /// <summary>The files of the project this host shows, for a dictionary that is only created once a template is applied. A host previews one project.</summary>
    public static PreviewProjectFiles? Current { get; private set; }

    /// <summary>The project's files, or null for markup shown without a build.</summary>
    public static PreviewProjectFiles? For(string? projectDirectory, Assembly? assembly)
    {
        if (assembly is null || string.IsNullOrWhiteSpace(projectDirectory) || !Path.IsPathFullyQualified(projectDirectory!)) return null;
        string directory = Path.GetFullPath(projectDirectory!);
        if (Current is { } current && ReferenceEquals(current._assembly, assembly)
            && string.Equals(current._directory.TrimEnd('\\', '/'), directory.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return current;
        return Current = new(directory, assembly);
    }

    /// <summary>
    /// What relative addresses in the file at <paramref name="path"/> are relative to: its place in the built assembly, the base
    /// compiled XAML has, or the file itself when it is outside the project or there is no build. Null for a path that is not absolute.
    /// </summary>
    public static Uri? BaseUri(PreviewProjectFiles? files, string? path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path!)) return null;
        string full = Path.GetFullPath(path!);
        return files?.ComponentUri(full) ?? new Uri(full, UriKind.Absolute);
    }

    private Uri? ComponentUri(string path)
    {
        if (!path.StartsWith(_directory, StringComparison.OrdinalIgnoreCase)) return null;
        string relative = string.Join("/", path[_directory.Length..].Split('\\', '/').Select(Uri.EscapeDataString));
        return new Uri(ApplicationRoot + _name + Component + relative, UriKind.Absolute);
    }

    /// <summary>Points the addresses in one element at the project's own files where the build is missing them or has an older copy.</summary>
    /// <param name="type">The element's type, when it is known.</param>
    /// <param name="previewNamespace">The namespace of <see cref="SavedDictionary"/>, declared on the document's root.</param>
    public void UseSavedFiles(XElement element, Type? type, Uri baseUri, XNamespace previewNamespace)
    {
        if (type is not null && typeof(ResourceDictionary).IsAssignableFrom(type))
        {
            if (element.Attribute("Source") is not { } source) return;
            KeepInProject(source, baseUri);
            UseSavedDictionary(element, type, source, baseUri, previewNamespace);
            return;
        }
        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration || Extension(attribute.Value) is not { } extension
                || extension.Equals(".xaml", StringComparison.OrdinalIgnoreCase)
                || !TakesFile(element, type, attribute, Pictures.Contains(extension))) continue;
            KeepInProject(attribute, baseUri);
            if (Locate(baseUri, attribute.Value) is not { } file || IsCurrent(file.Uri, file.Path)) continue;
            attribute.Value = new Uri(file.Path, UriKind.Absolute).AbsoluteUri;
        }
    }

    /// <summary>
    /// Writes a rooted address out in a file from outside the project, such as a linked view. That file is its own base, for the
    /// files beside it, and a rooted address would then lead to the root of the drive.
    /// </summary>
    private void KeepInProject(XAttribute address, Uri baseUri)
    {
        string value = address.Value;
        if (!baseUri.IsFile || !value.StartsWith('/') || value.StartsWith("//", StringComparison.Ordinal)) return;
        address.Value = ApplicationRoot + (value.IndexOf(Component, StringComparison.OrdinalIgnoreCase) < 0 ? _name + Component : "") + value[1..];
    }

    private void UseSavedDictionary(XElement element, Type type, XAttribute source, Uri baseUri, XNamespace previewNamespace)
    {
        if (Locate(baseUri, source.Value) is not { } file || IsDictionaryCurrent(file.Uri, file.Path, new(StringComparer.OrdinalIgnoreCase))) return;
        if (type == typeof(ResourceDictionary))
        {
            element.Name = previewNamespace + nameof(SavedDictionary);
            element.SetAttributeValue(nameof(SavedDictionary.File), file.Path);
            source.Remove();
        }
        // A dictionary class of the project's own does its own loading, from the address alone. It gets the file only where WPF can
        // read that as it is; otherwise the build's older copy is better than none.
        else if (Scan(file.Path).IsLoose || !IsBuilt(file.Uri)) source.Value = new Uri(file.Path, UriKind.Absolute).AbsoluteUri;
    }

    /// <summary>
    /// Whether an attribute with a file's name in it is an address, and not a text that looks like one. Only the property it sets can
    /// tell: a Tag or a Content may be shown as it is written, so those are left alone.
    /// </summary>
    private bool TakesFile(XElement element, Type? type, XAttribute attribute, bool isPicture)
    {
        string name = attribute.Name.LocalName;
        Type? taken;
        if (attribute.Name.Namespace == XNamespace.None && !name.Contains('.') && element.Name != Presentation + "Setter")
        {
            if (isPicture) type ??= PreviewDocument.ResolveFrameworkType(element.Name);
            taken = PropertyType(type, name);
        }
        // The rest takes longer to look up, and hardly ever names anything but a picture.
        else if (!isPicture) return false;
        else if (element.Name == Presentation + "Setter") taken = name == "Value" ? SetterType(element) : null;
        else taken = OwnedType(element, attribute.Name);
        return taken == typeof(Uri) || typeof(ImageSource).IsAssignableFrom(taken);
    }

    private static Type? PropertyType(Type? owner, string name) => owner is null ? null
        : PropertyWrappers.Find(owner, name)?.PropertyType
            ?? owner.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).FirstOrDefault(method => method.Name == "Get" + name)?.ReturnType;

    /// <summary>The type of the property an attribute names together with its owner, such as <c>Image.Source</c> or <c>local:Icon.Picture</c>.</summary>
    private Type? OwnedType(XElement element, XName attribute)
    {
        string name = attribute.LocalName;
        int dot = name.LastIndexOf('.');
        if (dot < 0) return null;
        var scope = attribute.Namespace == XNamespace.None ? element.GetDefaultNamespace() : attribute.Namespace;
        return PropertyType(PreviewDocument.ResolveType(scope + name[..dot], _assembly), name[(dot + 1)..]);
    }

    /// <summary>The type of the property a setter sets, or null when the markup does not tell.</summary>
    private Type? SetterType(XElement setter)
    {
        if (setter.Attribute("Property")?.Value.Trim() is not { Length: > 0 } property) return null;
        int dot = property.LastIndexOf('.');
        return PropertyType(dot < 0 ? SetterTarget(setter) : PreviewDocument.ResolveTypeValue(setter, property[..dot], _assembly), property[(dot + 1)..]);
    }

    /// <summary>The type of the element a setter applies to: the one it names in its template, or what its style or template is for.</summary>
    private Type? SetterTarget(XElement setter)
    {
        if (setter.Attribute("TargetName")?.Value is { } name)
        {
            var named = setter.Ancestors().FirstOrDefault(ancestor => ancestor.Name.Namespace == Presentation && ancestor.Name.LocalName.EndsWith("Template", StringComparison.Ordinal)
                && !ancestor.Name.LocalName.Contains('.'))?.Descendants().FirstOrDefault(element => (element.Attribute(XamlLanguage + "Name") ?? element.Attribute("Name"))?.Value == name);
            return named is null ? null : PreviewDocument.ResolveType(named.Name, _assembly);
        }
        var scope = setter.Ancestors().FirstOrDefault(ancestor => ancestor.Name == Presentation + "Style" || ancestor.Name == Presentation + "ControlTemplate");
        return scope?.Attribute("TargetType") is { } target ? PreviewDocument.ResolveTypeValue(scope, target.Value, _assembly) : null;
    }

    private static string? Extension(string address)
    {
        if (address.Length is 0 or > 1024 || address[0] == '{') return null;
        int dot = address.LastIndexOf('.');
        return dot < 0 || address.Length - dot is < 2 or > 6 || address.IndexOfAny(['/', '\\'], dot) >= 0 ? null : address[dot..];
    }

    /// <summary>The project file an address names. Null for another assembly's resource, a file elsewhere, and one that does not exist.</summary>
    private (Uri Uri, string Path)? Locate(Uri baseUri, string address)
    {
        if (!Uri.TryCreate(baseUri, address, out var uri) || !uri.AbsoluteUri.StartsWith(ApplicationRoot, StringComparison.OrdinalIgnoreCase)) return null;
        string relative = uri.AbsolutePath.TrimStart('/');
        int component = relative.IndexOf(Component, StringComparison.OrdinalIgnoreCase);
        if (component >= 0)
        {
            // The name can be followed by a version and a key.
            string name = Uri.UnescapeDataString(relative[..component]).Split(';')[0];
            if (!name.Equals(_name, StringComparison.OrdinalIgnoreCase)) return null;
            relative = relative[(component + Component.Length)..];
        }
        try
        {
            string path = Path.GetFullPath(Path.Combine(_directory, Uri.UnescapeDataString(relative)));
            return path.StartsWith(_directory, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? (uri, path) : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private bool IsCurrent(Uri uri, string path) => File.GetLastWriteTimeUtc(path) <= _built && IsBuilt(uri);

    /// <summary>Whether the build has the dictionary as it stands on disk, and every dictionary of the project's that it merges.</summary>
    private bool IsDictionaryCurrent(Uri uri, string path, HashSet<string> visited)
    {
        if (!visited.Add(path)) return true;
        if (!IsCurrent(uri, path)) return false;
        return Scan(path).Sources.All(source => Locate(uri, source) is not { } merged || IsDictionaryCurrent(merged.Uri, merged.Path, visited));
    }

    /// <summary>Asks WPF, which also looks in the satellite assembly of a localized build and among files copied beside it.</summary>
    private static bool IsBuilt(Uri uri)
    {
        try
        {
            var resource = Application.GetResourceStream(uri);
            resource?.Stream.Dispose();
            return resource is not null;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>What a dictionary file merges, read again only when the file has changed. A file that cannot be read merges nothing.</summary>
    private static DictionaryScan Scan(string path)
    {
        var file = new FileInfo(path);
        if (Scans.TryGetValue(path, out var known) && known.Written == file.LastWriteTimeUtc && known.Length == file.Length) return known.Scan;
        var sources = new List<string>();
        bool loose = true;
        try
        {
            using var stream = OpenShared(path);
            using var reader = XmlReader.Create(stream, Settings());
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                bool dictionary = reader.LocalName.EndsWith("ResourceDictionary", StringComparison.Ordinal);
                while (reader.MoveToNextAttribute())
                {
                    if (dictionary && reader.LocalName == "Source" && reader.NamespaceURI.Length == 0) sources.Add(reader.Value);
                    if (reader.NamespaceURI == XamlLanguage.NamespaceName && reader.LocalName is "Class" or "Shared"
                        || reader.Value.StartsWith("clr-namespace:", StringComparison.Ordinal) && !reader.Value.Contains(";assembly=", StringComparison.Ordinal)
                        || reader.LocalName.EndsWith("Source", StringComparison.Ordinal) && reader.Value.StartsWith('/'))
                        loose = false;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
        {
            loose = false;
        }
        var scan = new DictionaryScan(sources, loose);
        Scans[path] = (file.LastWriteTimeUtc, file.Length, scan);
        return scan;
    }

    /// <summary>Loads a dictionary of the project's from its file.</summary>
    public ResourceDictionary LoadSaved(string path)
    {
        string name = path.StartsWith(_directory, StringComparison.OrdinalIgnoreCase) ? path[_directory.Length..].Replace('\\', '/') : Path.GetFileName(path);
        if (!_loading.Add(path)) throw new InvalidOperationException($"{name} merges itself, directly or through another dictionary.");
        try
        {
            using var stream = OpenShared(path);
            using var text = new StreamReader(stream);
            return ReadDictionary(text.ReadToEnd(), path, this, _assembly);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Not chained: a failed render reports its innermost exception, and this message is the one that names the file.
            throw new InvalidOperationException($"{name} is newer than the last build and could not be read: {exception.GetBaseException().Message}");
        }
        finally
        {
            _loading.Remove(path);
        }
    }

    /// <summary>
    /// Reads a dictionary as loose XAML, as the view itself is read: what only compiled XAML may contain is left out, and the
    /// project's own namespaces name its assembly.
    /// </summary>
    public static ResourceDictionary ReadDictionary(string text, string? path, PreviewProjectFiles? files, Assembly? assembly) =>
        PreviewDocument.WithCache(text, () => ReadDictionaryCore(text, path, files, assembly));

    private static ResourceDictionary ReadDictionaryCore(string text, string? path, PreviewProjectFiles? files, Assembly? assembly)
    {
        var baseUri = BaseUri(files, path);
        using var reader = XmlReader.Create(new StringReader(text), Settings(), baseUri?.AbsoluteUri ?? "");
        var document = XDocument.Load(reader, LoadOptions.SetBaseUri | LoadOptions.SetLineInfo);
        var root = document.Root ?? throw new InvalidOperationException("it has no root element.");
        if (root.Name != Presentation + "ResourceDictionary") throw new InvalidOperationException("its root is not a ResourceDictionary.");
        var (previewNamespace, _) = PreviewDocument.DeclarePreviewNamespace(root);
        foreach (var element in root.DescendantsAndSelf().ToArray())
        {
            foreach (var attribute in element.Attributes().Where(PreviewDocument.IsCompiledOnly).ToArray()) attribute.Remove();
            // An event setter needs the code-behind a loose dictionary does not have.
            if (element.Name == Presentation + "EventSetter")
            {
                element.Remove();
                continue;
            }
            if (!element.HasAttributes) continue;
            var type = PreviewDocument.ResolveType(element.Name, assembly);
            foreach (var attribute in element.Attributes().Where(attribute => PreviewDocument.IsEventHandler(element, type, attribute, assembly)).ToArray()) attribute.Remove();
            if (element.Name.LocalName == "ResourceDictionary" && element.Attribute("Source") is { } source) PreviewDocument.QualifyComponent(source);
            if (baseUri is not null) files?.UseSavedFiles(element, type, baseUri, previewNamespace);
        }
        if (assembly is not null) PreviewDocument.QualifyProjectNamespaces(root, assembly);
        using var markup = document.CreateReader();
        return XamlReader.Load(markup) as ResourceDictionary ?? throw new InvalidOperationException("it did not load as a ResourceDictionary.");
    }

    private static XmlReaderSettings Settings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaximumDictionaryLength
    };

    /// <summary>An editor can be saving the file.</summary>
    private static FileStream OpenShared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}

/// <summary>
/// Stands in the loaded markup for a merged dictionary that was saved after the last build, or that the build does not have. The
/// dictionary is read from its file with the project's types named in full, which WPF does not do for a file it loads itself.
/// </summary>
[SuppressMessage("Design", "CA1010", Justification = "A WPF resource dictionary is not a generic collection.")]
public sealed class SavedDictionary : ResourceDictionary
{
    public string? File
    {
        get;
        set
        {
            field = value;
            if (value is null || PreviewProjectFiles.Current is not { } files) return;
            MergedDictionaries.Add(files.LoadSaved(value));
        }
    }
}
