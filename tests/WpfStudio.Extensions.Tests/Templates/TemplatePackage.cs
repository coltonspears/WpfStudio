using System.IO.Compression;
using System.Text;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Templates;

/// <summary>
/// Builds the package of an extension that brings templates.
/// </summary>
internal static class TemplatePackage
{
    private const string Manifest = """
        <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
          <Metadata>
            <Identity Id="Sample.Templates" Version="1.0" Language="en-US" Publisher="Ada Example" />
            <DisplayName>Sample Templates</DisplayName>
            <Description>Begins things.</Description>
          </Metadata>
          <Installation><InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.0,19.0)" /></Installation>
          <Assets>
            <Asset Type="Microsoft.VisualStudio.ItemTemplate" Path="ItemTemplates" />
            <Asset Type="Microsoft.VisualStudio.ProjectTemplate" Path="ProjectTemplates" />
            <Asset Type="Microsoft.VisualStudio.Assembly" Path="SampleTemplates.dll" />
          </Assets>
        </PackageManifest>
        """;

    private const string Item = """
        <VSTemplate Version="3.0.0" Type="Item" xmlns="http://schemas.microsoft.com/developer/vstemplate/2005">
          <TemplateData>
            <DefaultName>Widget.cs</DefaultName>
            <Name>Widget</Name>
            <Description>A widget with its parts</Description>
            <ProjectType>CSharp</ProjectType>
            <SortOrder>10</SortOrder>
          </TemplateData>
          <TemplateContent>
            <ProjectItem ReplaceParameters="true" TargetFileName="$fileinputname$.cs">Widget.cs</ProjectItem>
            <ProjectItem ReplaceParameters="true" TargetFileName="$fileinputname$.cs/$fileinputname$.Parts.cs">Parts.cs</ProjectItem>
            <ProjectItem TargetFileName="$fileinputname$.skipped.cs">Parts.cs</ProjectItem>
          </TemplateContent>
          <WizardExtension>
            <Assembly>SampleTemplates, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null</Assembly>
            <FullClassName>SampleTemplates.Wizard</FullClassName>
          </WizardExtension>
          <WizardData><colour>blue</colour></WizardData>
        </VSTemplate>
        """;

    private const string Group = """
        <VSTemplate Version="3.0.0" Type="ProjectGroup" xmlns="http://schemas.microsoft.com/developer/vstemplate/2005">
          <TemplateData><Name>Tool with tests</Name><ProjectType>CSharp</ProjectType></TemplateData>
          <TemplateContent>
            <ProjectCollection>
              <ProjectTemplateLink ProjectName="$safeprojectname$" CopyParameters="true">Tool\Tool.vstemplate</ProjectTemplateLink>
              <SolutionFolder Name="tests">
                <ProjectTemplateLink ProjectName="$safeprojectname$.Tests" CopyParameters="true">Tool\Tool.vstemplate</ProjectTemplateLink>
              </SolutionFolder>
            </ProjectCollection>
          </TemplateContent>
        </VSTemplate>
        """;

    private const string Project = """
        <VSTemplate Version="3.0.0" Type="Project" xmlns="http://schemas.microsoft.com/developer/vstemplate/2005">
          <TemplateData><Name>Tool</Name><ProjectType>CSharp</ProjectType></TemplateData>
          <TemplateContent>
            <Project File="Tool.csproj" ReplaceParameters="true">
              <ProjectItem ReplaceParameters="true" OpenInEditor="true">Program.cs</ProjectItem>
              <Folder Name="Data" TargetFolderName="Words"><ProjectItem>plain.txt</ProjectItem></Folder>
            </Project>
            <CustomParameters><CustomParameter Name="$greeting$" Value="Hello from $projectname$"/></CustomParameters>
          </TemplateContent>
        </VSTemplate>
        """;

    /// <summary>
    /// Writes the package.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void Write(string file)
    {
        var wizard = SampleExtension.Compile("SampleTemplates", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Host", "Data", "SampleWizard.txt")));
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        Add(package, "extension.vsixmanifest", Manifest);
        Add(package, "SampleTemplates.dll", wizard);
        Add(package, "ItemTemplates/CSharp/1033/Widget.zip", Zip(
            ("Widget.vstemplate", Item),
            ("Widget.cs", "namespace $rootnamespace$;\r\n$if$ ($targetframeworkversion$ >= 8.0)// new\r\n$else$// old\r\n$endif$class $safeitemname$ { /* $colour$ $unknown$ */ }"),
            ("Parts.cs", "class $safeitemrootname$Parts; // $itemname$")));
        Add(package, "ProjectTemplates/Tools.vstemplate", Group);
        Add(package, "ProjectTemplates/Tool/Tool.vstemplate", Project);
        Add(package, "ProjectTemplates/Tool/Tool.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><!-- $ext_safeprojectname$ --></Project>");
        Add(package, "ProjectTemplates/Tool/Program.cs", "namespace $safeprojectname$; // $greeting$");
        Add(package, "ProjectTemplates/Tool/Data/plain.txt", "$projectname$");
    }

    private static byte[] Zip(params (string Path, string Text)[] files)
    {
        using var content = new MemoryStream();
        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, text) in files)
            {
                Add(zip, path, text);
            }
        }

        return content.ToArray();
    }

    private static void Add(ZipArchive package, string path, string content) => Add(package, path, Encoding.UTF8.GetBytes(content));

    private static void Add(ZipArchive package, string path, byte[] content)
    {
        using var entry = package.CreateEntry(path).Open();
        entry.Write(content);
    }
}
