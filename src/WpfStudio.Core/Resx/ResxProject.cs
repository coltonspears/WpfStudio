using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Resx;

/// <summary>How a project generates a .resx file's class: the tool named on its item, and the namespace it asks for.</summary>
public sealed record ResxGeneratorItem(string Generator, string? CustomToolNamespace, string? LastGenOutput)
{
    public bool IsPublic => Generator.Equals("PublicResXFileCodeGenerator", StringComparison.OrdinalIgnoreCase);
    public bool GeneratesClass => Generator.Equals("ResXFileCodeGenerator", StringComparison.OrdinalIgnoreCase) || IsPublic;
}

/// <summary>What a .resx file's project says about it: the namespaces names derive from and the item that names the generator.</summary>
public sealed record ResxProject(string ProjectPath, string RootNamespace, string AssemblyName, bool IsSdkStyle, ResxGeneratorItem? Item)
{
    public string Directory => Path.GetDirectoryName(ProjectPath) ?? "";

    /// <summary>The project file in the folder of <paramref name="resxPath"/> or the nearest folder above it, or null.</summary>
    public static string? FindProjectFile(string resxPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(resxPath));
        while (directory is not null)
        {
            try
            {
                if (System.IO.Directory.EnumerateFiles(directory, "*.csproj").OrderBy(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } project) return project;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
            directory = Path.GetDirectoryName(directory);
        }
        return null;
    }

    /// <summary>Reads the project text; a project that is not readable XML gives names from the file name and no item.</summary>
    public static ResxProject Read(string projectPath, string projectText, string resxPath)
    {
        var fallback = Path.GetFileNameWithoutExtension(projectPath);
        XDocument document;
        try
        {
            document = XDocument.Parse(projectText);
        }
        catch (XmlException)
        {
            return new(projectPath, Sanitize(fallback), fallback, true, null);
        }
        var root = document.Root!;
        bool sdk = root.Attribute("Sdk") is not null || root.Elements().Any(element => element.Name.LocalName == "Sdk");
        string? Property(string name) => root.Elements().Where(element => element.Name.LocalName == "PropertyGroup")
            .SelectMany(group => group.Elements()).LastOrDefault(element => element.Name.LocalName == name && !element.Value.Contains("$(", StringComparison.Ordinal))?.Value.Trim();
        var assembly = Property("AssemblyName") is { Length: > 0 } a ? a : fallback;
        var rootNamespace = Property("RootNamespace") is { Length: > 0 } r ? r : Sanitize(assembly);
        var relative = Path.GetRelativePath(Path.GetDirectoryName(projectPath)!, Path.GetFullPath(resxPath));
        ResxGeneratorItem? item = null;
        foreach (var element in root.Elements().Where(element => element.Name.LocalName == "ItemGroup").SelectMany(group => group.Elements())
            .Where(element => element.Name.LocalName == "EmbeddedResource"))
        {
            var include = element.Attribute("Update")?.Value ?? element.Attribute("Include")?.Value;
            if (include is null || !SamePath(include, relative)) continue;
            string? Child(string name) => element.Elements().FirstOrDefault(child => child.Name.LocalName == name)?.Value.Trim()
                ?? element.Attribute(name)?.Value.Trim();
            if (Child("Generator") is { Length: > 0 } generator) item = new(generator, Child("CustomToolNamespace"), Child("LastGenOutput"));
        }
        return new(projectPath, rootNamespace, assembly, sdk, item);
    }

    /// <summary>
    /// The class Visual Studio would generate for <paramref name="resxPath"/> in this project: in the item's custom tool
    /// namespace or the root namespace and folders, named after the file, read from the manifest resource MSBuild embeds.
    /// </summary>
    public ResxClassOptions DefaultClassOptions(string resxPath, bool isPublic)
    {
        var folderNamespace = ResxClassGenerator.NamespaceFor(RootNamespace, Directory, resxPath);
        var baseName = Path.GetFileNameWithoutExtension(resxPath);
        var ns = Item?.CustomToolNamespace is { Length: > 0 } custom ? custom : folderNamespace;
        var className = ResxClassGenerator.PropertyName(baseName) ?? "Resources";
        var resource = folderNamespace.Length == 0 ? baseName : $"{folderNamespace}.{baseName}";
        return new ResxClassOptions(ns, className, resource, isPublic);
    }

    /// <summary>
    /// The project text with the items Visual Studio adds when it gives a .resx a generated class: the class's Compile item
    /// nested under the .resx, and the .resx's generator. Null when the project already names a generator for it, or it is
    /// not an SDK-style project, whose file lists are not edited here.
    /// </summary>
    public string? WithGeneratorItems(string projectText, string resxPath, bool isPublic)
    {
        if (!IsSdkStyle || Item is { GeneratesClass: true }) return null;
        var relative = Path.GetRelativePath(Directory, Path.GetFullPath(resxPath)).Replace('/', '\\');
        var designer = Path.ChangeExtension(relative, null) + ".Designer.cs";
        var resxName = Path.GetFileName(resxPath);
        var designerName = Path.GetFileNameWithoutExtension(resxPath) + ".Designer.cs";
        var newLine = ResxFile.DetectNewLine(projectText);
        int close = projectText.LastIndexOf("</Project>", StringComparison.Ordinal);
        if (close < 0) return null;
        // An indentation of two spaces is what new SDK projects use; copy the file's own when it has one.
        var indent = IndentOfFirstChild(projectText) ?? "  ";
        var lines = new[]
        {
            "<ItemGroup>",
            $"{indent}<Compile Update=\"{Escape(designer)}\">",
            $"{indent}{indent}<DesignTime>True</DesignTime>",
            $"{indent}{indent}<AutoGen>True</AutoGen>",
            $"{indent}{indent}<DependentUpon>{Escape(resxName)}</DependentUpon>",
            $"{indent}</Compile>",
            $"{indent}<EmbeddedResource Update=\"{Escape(relative)}\">",
            $"{indent}{indent}<Generator>{(isPublic ? "PublicResXFileCodeGenerator" : "ResXFileCodeGenerator")}</Generator>",
            $"{indent}{indent}<LastGenOutput>{Escape(designerName)}</LastGenOutput>",
            $"{indent}</EmbeddedResource>",
            "</ItemGroup>",
        };
        var block = newLine + string.Join(newLine, lines.Select(line => indent + line)) + newLine;
        int lineStart = close;
        while (lineStart > 0 && projectText[lineStart - 1] is ' ' or '\t') lineStart--;
        bool ownLine = lineStart == 0 || projectText[lineStart - 1] == '\n';
        return ownLine ? projectText.Insert(lineStart, block) : projectText.Insert(close, newLine + block);
    }

    private static string? IndentOfFirstChild(string text)
    {
        int project = text.IndexOf("<Project", StringComparison.Ordinal);
        if (project < 0) return null;
        int lineEnd = text.IndexOf('\n', project);
        if (lineEnd < 0) return null;
        int i = lineEnd + 1, start = i;
        while (i < text.Length && text[i] is ' ' or '\t') i++;
        return i > start && i < text.Length && text[i] == '<' ? text[start..i] : null;
    }

    private static string Escape(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace("\"", "&quot;");

    private static bool SamePath(string a, string b) =>
        a.Replace('/', '\\').TrimStart('.', '\\').Equals(b.Replace('/', '\\').TrimStart('.', '\\'), StringComparison.OrdinalIgnoreCase);

    private static string Sanitize(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '.' ? c : '_').ToArray();
        var result = new string(chars);
        return result.Length > 0 && char.IsDigit(result[0]) ? "_" + result : result;
    }
}

/// <summary>
/// Whether a neutral .resx has a strongly typed class and what it is: read from its existing generated <c>Designer.cs</c>,
/// else from a project item that names Visual Studio's generator, else none.
/// </summary>
public sealed record ResxClassInfo(string ResxPath, ResxClassOptions? Options, ResxProject? Project, bool DesignerExists, bool DesignerIsGenerated)
{
    public bool HasClass => Options is not null;
    public string DesignerPath => Path.Combine(Path.GetDirectoryName(ResxPath) ?? "", Path.GetFileNameWithoutExtension(ResxPath) + ".Designer.cs");
    public string DesignerName => Path.GetFileName(DesignerPath);

    /// <summary>The info line of the table: which file holds the class, or that there is none.</summary>
    public string Summary => HasClass
        ? $"Strongly typed class: {DesignerName} ({(Options!.IsPublic ? "public" : "internal")} {Options.FullName}), updated on save"
        : DesignerExists ? $"Strongly typed class: none ({DesignerName} exists but was not generated from this file)" : "Strongly typed class: none";

    /// <summary>
    /// Whether saving the .resx may replace the class with <paramref name="generated"/> without asking: only when the project
    /// names Visual Studio's generator for it, or when the designer is exactly what this editor would have generated from the
    /// .resx as it was last saved (<paramref name="previousResxText"/>), so nobody changed it by hand. Anything else, such as a
    /// class kept by hand or written by another tool, is shown for review first.
    /// </summary>
    public ResxRegeneration RegenerationOnSave(string? designerText, string generated, string? previousResxText, Func<string, string?>? readFile = null)
    {
        if (designerText == generated) return ResxRegeneration.Unchanged;
        if (!HasClass) return ResxRegeneration.Review;
        if (Project?.Item is { GeneratesClass: true }) return ResxRegeneration.Silent;
        if (designerText is null || previousResxText is null || ResxFile.TryParse(previousResxText, out _) is not { } previous) return ResxRegeneration.Review;
        return ResxClassGenerator.Generate(previous.Entries, Options!, readFile) == designerText ? ResxRegeneration.Silent : ResxRegeneration.Review;
    }

    public static ResxClassInfo Describe(string resxPath, string? designerText, string? projectPath, string? projectText)
    {
        var project = projectPath is not null && projectText is not null ? ResxProject.Read(projectPath, projectText, resxPath) : null;
        if (designerText is not null && ResxClassGenerator.ReadOptions(designerText) is { } existing)
            return new(resxPath, existing, project, true, true);
        if (designerText is null && project?.Item is { GeneratesClass: true } item)
            return new(resxPath, project.DefaultClassOptions(resxPath, item.IsPublic), project, false, false);
        return new(resxPath, null, project, designerText is not null, false);
    }
}

/// <summary>What saving a .resx does to its generated class: nothing, a quiet update, or an update the user reviews first.</summary>
public enum ResxRegeneration { Unchanged, Silent, Review }
