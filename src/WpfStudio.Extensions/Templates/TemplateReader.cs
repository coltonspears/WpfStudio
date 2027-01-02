using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Templates;

/// <summary>
/// Reads <c>.vstemplate</c> files.
/// </summary>
public static class TemplateReader
{
    /// <summary>
    /// Reads a template.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="source">The name of the extension that brings it.</param>
    /// <returns>The template.</returns>
    /// <exception cref="InvalidVsixException">The file isn't a template.</exception>
    public static ExtensionTemplate Read(string file, string source)
    {
        var root = Load(file);
        var data = root.Child("TemplateData");
        var content = root.Child("TemplateContent");
        var project = content.Child("Project");

        return new ExtensionTemplate
        {
            File = Path.GetFullPath(file),
            Kind = KindOf(root.Value("Type")),
            Name = data.Text("Name") is { Length: > 0 } name ? name : Path.GetFileNameWithoutExtension(file),
            Source = source,
            Description = data.Text("Description"),
            Language = data.Text("ProjectType"),
            DefaultName = data.Text("DefaultName"),
            Order = int.TryParse(data.Text("SortOrder"), CultureInfo.InvariantCulture, out var order) ? order : 100,
            IsHidden = IsTrue(data.Text("Hidden")),
            ProjectFile = project is null ? null : new TemplateFile(project.Value("File"), project.Value("TargetFileName")) { IsFilled = IsTrue(project.Value("ReplaceParameters")) },
            Files = [.. FilesIn(project ?? content, "", "")],
            Projects = [.. content.Child("ProjectCollection")?.Descendants().Where(element => element.Name.LocalName == "ProjectTemplateLink").Select(LinkOf) ?? []],
            Parameters = ParametersOf(content),
            Wizards = [.. root.Children("WizardExtension").Select(wizard => new TemplateWizard(wizard.Text("Assembly"), wizard.Text("FullClassName")))],
            WizardData = string.Concat(root.Children("WizardData").Nodes())
        };
    }

    private static XElement Load(string file)
    {
        try
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

            return XDocument.Load(reader).Root is { Name.LocalName: "VSTemplate" } root
                ? root
                : throw new InvalidVsixException($"{Path.GetFileName(file)} isn't a template.");
        }
        catch (XmlException error)
        {
            throw new InvalidVsixException($"{Path.GetFileName(file)} can't be read: {error.Message}", error);
        }
    }

    private static TemplateKind KindOf(string type) => type.ToUpperInvariant() switch
    {
        "PROJECT"      => TemplateKind.Project,
        "PROJECTGROUP" => TemplateKind.ProjectGroup,
        _              => TemplateKind.Item
    };

    private static IEnumerable<TemplateFile> FilesIn(XElement? parent, string source, string target)
    {
        foreach (var element in parent?.Elements() ?? [])
        {
            switch (element.Name.LocalName)
            {
                case "Folder":
                    var name = element.Value("Name");
                    var renamed = element.Value("TargetFolderName") is { Length: > 0 } own ? own : name;
                    foreach (var file in FilesIn(element, Path.Combine(source, name), Path.Combine(target, renamed)))
                    {
                        yield return file;
                    }

                    break;
                case "ProjectItem":
                    yield return FileOf(element, source, target);

                    break;
            }
        }
    }

    private static TemplateFile FileOf(XElement element, string source, string target)
    {
        var (from, to) = (element.Value.Trim(), element.Value("TargetFileName"));

        // Without a name of its own the file of an item gets the name that the user types, unless it is in a folder.
        var place = to.Length > 0 || target.Length > 0 ? Path.Combine(target, to.Length > 0 ? to : from) : "";

        return new TemplateFile(Path.Combine(source, from), place)
        {
            IsFilled = IsTrue(element.Value("ReplaceParameters")),
            IsOpened = IsTrue(element.Value("OpenInEditor")),
            CustomTool = element.Value("CustomTool")
        };
    }

    private static TemplateProject LinkOf(XElement element) => new(element.Value("ProjectName"), element.Value.Trim(), IsTrue(element.Value("CopyParameters")));

    private static Dictionary<string, string> ParametersOf(XElement? content)
    {
        var parameters = new Dictionary<string, string>();
        foreach (var parameter in content.Child("CustomParameters").Children("CustomParameter"))
        {
            parameters[parameter.Value("Name")] = parameter.Value("Value");
        }

        return parameters;
    }

    private static bool IsTrue(string value) => value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
}
