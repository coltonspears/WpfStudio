using System.IO.Compression;
using System.Resources;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Extensions.Host.Loading;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// Builds the package of a small extension, the way one is built for Visual Studio.
/// </summary>
internal static class SampleExtension
{
    // The names that the samples use, in place of those of the assemblies that stand in for Visual Studio's. They are not longer,
    // because the files around them stay as they are.
    private static readonly Dictionary<string, string> s_originals = new()
    {
        ["WpfStudio.VisualStudio.Compat"] = "Microsoft.VisualStudio.Shell",
        ["WpfStudio.VisualStudio.Editor"] = "Microsoft.VisualStudio.Editor",
    };

    private const string Manifest = """
        <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
          <Metadata>
            <Identity Id="Sample.Extension" Version="1.0" Language="en-US" Publisher="Ada Example" />
            <DisplayName>Sample Extension</DisplayName>
            <Description>Shows things.</Description>
          </Metadata>
          <Installation><InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.0,19.0)" /></Installation>
          <Assets><Asset Type="Microsoft.VisualStudio.VsPackage" Path="Sample.pkgdef" /><Asset Type="Microsoft.VisualStudio.MefComponent" Path="Sample.dll" /></Assets>
        </PackageManifest>
        """;

    private const string EditorManifest = """
        <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
          <Metadata>
            <Identity Id="Sample.Editor" Version="1.0" Language="en-US" Publisher="Ada Example" />
            <DisplayName>Sample Editor</DisplayName>
            <Description>Marks a corner.</Description>
          </Metadata>
          <Installation><InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.0,19.0)" /></Installation>
          <Assets><Asset Type="Microsoft.VisualStudio.MefComponent" Path="SampleEditor.dll" /></Assets>
        </PackageManifest>
        """;

    private const string TreeManifest = """
        <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
          <Metadata>
            <Identity Id="Sample.Tree" Version="1.0" Language="en-US" Publisher="Ada Example" />
            <DisplayName>Sample Tree</DisplayName>
            <Description>Adds notes to Solution Explorer.</Description>
          </Metadata>
          <Installation><InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.0,19.0)" /></Installation>
          <Assets><Asset Type="Microsoft.VisualStudio.MefComponent" Path="SampleTree.dll" /></Assets>
        </PackageManifest>
        """;

    private const string SettingsPackageManifest = """
        <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
          <Metadata>
            <Identity Id="Sample.Settings" Version="1.0" Language="en-US" Publisher="Ada Example" />
            <DisplayName>Sample Settings</DisplayName>
            <Description>Can be set up.</Description>
          </Metadata>
          <Installation><InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.0,19.0)" /></Installation>
          <Assets><Asset Type="Microsoft.VisualStudio.VsPackage" Path="Settings.pkgdef" /></Assets>
        </PackageManifest>
        """;

    private const string SettingsRegistration = """
        [$RootKey$\SettingsManifests\{66666666-2222-3333-4444-555555555555}]
        @="Sample"
        "ManifestPath"="$PackageFolder$\settings.json"
        "CacheTag"=qword:0000000000000001
        """;

    private const string ModelManifest = """
        <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
          <Metadata>
            <Identity Id="Sample.Model" Version="1.0" Language="en-US" Publisher="Ada Example" />
            <DisplayName>Sample Model</DisplayName>
            <Description>Counts.</Description>
          </Metadata>
          <Installation ExtensionType="VisualStudio.Extensibility"><InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.9,19.0)" /></Installation>
          <Assets />
        </PackageManifest>
        """;

    private const string ModelTexts = """
        { "Sample.Menu": "Sample tools", "Sample.Count": "&Count", "Sample.Server": "Foo server" }
        """;

    private const string ModelView = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                      xmlns:vs="http://schemas.microsoft.com/visualstudio/extensibility/2022/xaml"
                      xmlns:styles="clr-namespace:Microsoft.VisualStudio.Shell;assembly=Microsoft.VisualStudio.Shell.15.0"
                      xmlns:colors="clr-namespace:Microsoft.VisualStudio.PlatformUI;assembly=Microsoft.VisualStudio.Shell.15.0">
          <StackPanel>
            <TextBlock Text="{Binding Text}" Foreground="{DynamicResource {x:Static colors:EnvironmentColors.ToolWindowTextBrushKey}}" />
            <Button Content="Press" Command="{Binding Press}" CommandParameter="click" Style="{StaticResource {x:Static styles:VsResourceKeys.ButtonStyleKey}}" />
            <ItemsControl ItemsSource="{Binding Items}" />
            <vs:Image Source="Add" />
          </StackPanel>
        </DataTemplate>
        """;

    private const string GeneratorManifest = """
        <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
          <Metadata>
            <Identity Id="Sample.Generator" Version="1.0" Language="en-US" Publisher="Ada Example" />
            <DisplayName>Sample Generator</DisplayName>
            <Description>Counts letters.</Description>
          </Metadata>
          <Installation><InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.0,19.0)" /></Installation>
          <Assets><Asset Type="Microsoft.VisualStudio.VsPackage" Path="SampleTools.pkgdef" /></Assets>
        </PackageManifest>
        """;

    private const string GeneratorRegistration = """
        [$RootKey$\Generators\{FAE04EC1-301F-11D3-BF4B-00C04F79EFBC}\WordGenerator]
        @="Counts letters"
        "CLSID"="{77777777-2222-3333-4444-555555555555}"
        "GeneratesDesignTimeSource"=dword:00000001
        [$RootKey$\CLSID\{77777777-2222-3333-4444-555555555555}]
        @="SampleTools.WordGenerator"
        "InprocServer32"="$WinDir$\SYSTEM32\MSCOREE.DLL"
        "Class"="SampleTools.WordGenerator"
        "CodeBase"="$PackageFolder$\SampleTools.dll"
        "ThreadingModel"="Both"
        """;

    private const string Registration = """
        [$RootKey$\Packages\{11111111-2222-3333-4444-555555555555}]
        @="SamplePackage"
        "Class"="Sample.SamplePackage"
        "CodeBase"="$PackageFolder$\Sample.dll"
        "AllowsBackgroundLoad"=dword:00000001
        [$RootKey$\Menus]
        "{11111111-2222-3333-4444-555555555555}"=", Menus.ctmenu, 1"
        [$RootKey$\AutoLoadPackages\{adfc4e61-0397-11d1-9f4e-00a0c911004f}]
        "{11111111-2222-3333-4444-555555555555}"=dword:00000002
        [$RootKey$\ToolWindows\{99999999-2222-3333-4444-555555555555}]
        @="{11111111-2222-3333-4444-555555555555}"
        "Name"="Sample.SampleWindow"
        [$RootKey$\ToolsOptionsPages\Sample\General]
        "Package"="{11111111-2222-3333-4444-555555555555}"
        "Page"="{88888888-2222-3333-4444-555555555555}"
        """;

    /// <summary>
    /// Writes the package.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void Write(string file)
    {
        var data = Path.Combine(AppContext.BaseDirectory, "Host", "Data");
        var menus = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Menus", "Data", "small.cto"));
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        Add(package, "extension.vsixmanifest", System.Text.Encoding.UTF8.GetBytes(Manifest));
        Add(package, "Sample.pkgdef", System.Text.Encoding.UTF8.GetBytes(Registration));
        Add(package, "Sample.dll", Compile("Sample", File.ReadAllText(Path.Combine(data, "SamplePackage.txt")), new ResourceDescription("VSPackage.resources", () => ResourcesWith(menus), true)));
    }

    /// <summary>
    /// Writes a package that only describes settings.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void WriteSettings(string file)
    {
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        Add(package, "extension.vsixmanifest", System.Text.Encoding.UTF8.GetBytes(SettingsPackageManifest));
        Add(package, "Settings.pkgdef", System.Text.Encoding.UTF8.GetBytes(SettingsRegistration));
        Add(package, "settings.json", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Host", "Data", "settings.json")));
    }

    /// <summary>
    /// Writes a package that only has something for editors.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void WriteEditor(string file)
    {
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        Add(package, "extension.vsixmanifest", System.Text.Encoding.UTF8.GetBytes(EditorManifest));
        Add(package, "SampleEditor.dll", Compile("SampleEditor", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Host", "Data", "SampleEditor.txt"))));
    }

    /// <summary>
    /// Writes a package that only has entries for Solution Explorer.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void WriteTree(string file)
    {
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        Add(package, "extension.vsixmanifest", System.Text.Encoding.UTF8.GetBytes(TreeManifest));
        Add(package, "SampleTree.dll", Compile("SampleTree", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Host", "Data", "SampleTree.txt"))));
    }

    /// <summary>
    /// Writes a package that only has a custom tool.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void WriteGenerator(string file)
    {
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        Add(package, "extension.vsixmanifest", System.Text.Encoding.UTF8.GetBytes(GeneratorManifest));
        Add(package, "SampleTools.pkgdef", System.Text.Encoding.UTF8.GetBytes(GeneratorRegistration));
        Add(package, "SampleTools.dll", Compile("SampleTools", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Host", "Data", "SampleGenerator.txt"))));
    }

    /// <summary>
    /// Writes a package of the newer model.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void WriteModel(string file) => WriteModel(file, "");

    /// <summary>
    /// Writes a package of the newer model that keeps its library in a folder, as those with an older part as well do.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void WriteModelInAFolder(string file) => WriteModel(file, "OutOfProc/");

    /// <summary>
    /// Writes a package of the newer model with two extensions in it that call each other.
    /// </summary>
    /// <param name="file">The file to write.</param>
    public static void WriteHalves(string file)
    {
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        Add(package, "extension.vsixmanifest", System.Text.Encoding.UTF8.GetBytes(ModelManifest.Replace("Sample.Model", "Sample.Halves", StringComparison.Ordinal)));
        Add(package, "SampleHalfInside.dll", Compile("SampleHalfInside", ReadData("SampleHalfInside.txt")));
        Add(package, "OutOfProc/SampleHalfOutside.dll", Compile("SampleHalfOutside", ReadData("SampleHalfOutside.txt")));
    }

    private static void WriteModel(string file, string folder)
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Host", "Data", "SampleModel.txt"));
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        Add(package, "extension.vsixmanifest", System.Text.Encoding.UTF8.GetBytes(ModelManifest));
        Add(package, ".vsextension/string-resources.json", System.Text.Encoding.UTF8.GetBytes(ModelTexts));
        Add(package, folder + "SampleModel.dll", Compile("SampleModel", source, new ResourceDescription("SampleModel.SampleControl.xaml", () => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ModelView)), true)));
    }

    /// <summary>
    /// Compiles a library that asks for Visual Studio's assemblies by their own names.
    /// </summary>
    /// <param name="name">The library's name.</param>
    /// <param name="source">Its code.</param>
    /// <param name="resources">The files in it.</param>
    /// <returns>The library.</returns>
    public static byte[] Compile(string name, string source, params ResourceDescription[] resources)
    {
        var references = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator)
            .Where(file => !Path.GetFileName(file).StartsWith("WpfStudio", StringComparison.Ordinal))
            .Select(file => (MetadataReference)MetadataReference.CreateFromFile(file))
            .Concat(StandInAssemblies.Sources.Select(source => MetadataReference.CreateFromImage(WithOriginalNames(File.ReadAllBytes(source.Location)))));
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var library = new MemoryStream();
        var result = compilation.Emit(library, manifestResources: resources);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));

        return library.ToArray();
    }

    private static string ReadData(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Host", "Data", name));

    private static MemoryStream ResourcesWith(byte[] menus)
    {
        var stream = new MemoryStream();
        var writer = new ResourceWriter(stream);
        writer.AddResource("Menus.ctmenu", menus);
        writer.AddResource("110", "Sample product");
        writer.Generate();
        stream.Position = 0;

        return stream;
    }

    private static byte[] WithOriginalNames(byte[] image)
    {
        foreach (var (name, original) in s_originals)
        {
            var old = System.Text.Encoding.ASCII.GetBytes(name + "\0");
            var replacement = System.Text.Encoding.ASCII.GetBytes(original.PadRight(old.Length, '\0'));
            for (var at = image.AsSpan().IndexOf(old); at >= 0; at = image.AsSpan().IndexOf(old))
            {
                replacement.CopyTo(image, at);
            }
        }

        return image;
    }

    private static void Add(ZipArchive package, string path, byte[] content)
    {
        using var entry = package.CreateEntry(path).Open();
        entry.Write(content);
    }
}
