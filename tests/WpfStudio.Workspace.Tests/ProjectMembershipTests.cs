using WpfStudio.Core.Wpf;

namespace WpfStudio.Workspace.Tests;

/// <summary>Which files MSBuild says a project has, and what excluding and including them in its project file changes.</summary>
public sealed class ProjectMembershipTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-Membership-").FullName;
    private string ProjectPath => At("Shop.csproj");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    private void Write(string text, params string[] parts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(parts))!);
        File.WriteAllText(At(parts), text);
    }

    private async Task<string[]> KindsOfAsync(string name) =>
        [.. (await ProjectDiscovery.EvaluateAsync(ProjectPath, "Debug", null, default)).Files.Where(file => file.Name == name).Select(file => file.Kind)];

    private async Task<string[]> FilesAsync() =>
        [.. (await ProjectDiscovery.EvaluateAsync(ProjectPath, "Debug", null, default)).Files.Select(file => Path.GetRelativePath(_root, file.Path)).Order(StringComparer.OrdinalIgnoreCase)];

    private void Apply(Func<ProjectFileEditor, Core.Documents.FileChange?> edit) =>
        File.WriteAllText(ProjectPath, edit(new(ProjectPath, File.ReadAllText(ProjectPath)))!.After);

    [Fact]
    public async Task ResourcesAreListedAndExcludedFilesAreNot()
    {
        Write("""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0-windows</TargetFramework>
                <UseWPF>true</UseWPF>
              </PropertyGroup>
              <ItemGroup>
                <Resource Include="logo.png" />
              </ItemGroup>
            </Project>
            """, "Shop.csproj");
        Write("class Order { }", "Order.cs");
        Write("<root />", "Strings.resx");
        Write("", "logo.png");
        Write("<UserControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" />", "Main.xaml");
        Write("class Gone { }", "Old", "Gone.cs");
        Write("{ }", "Old", "gone.json");
        Write("class Deep { }", "Old", "Deep", "Deep.cs");
        string[] all = ["logo.png", "Main.xaml", @"Old\Deep\Deep.cs", @"Old\Gone.cs", @"Old\gone.json", "Order.cs", "Strings.resx"];
        Assert.Equal(all, await FilesAsync());
        var kinds = await KindsOfAsync("logo.png");
        Assert.Contains("Resource", kinds);
        var before = File.ReadAllText(ProjectPath);

        string[] files = [At("logo.png"), At("Main.xaml"), At("Strings.resx")];
        Apply(editor => editor.ExcludeItems(files, [At("Old")], everyFile: false));
        Assert.Equal(["Order.cs"], await FilesAsync());
        Apply(editor => editor.IncludeItems([At("logo.png")], [], everyFile: false));
        Assert.Equal(kinds, await KindsOfAsync("logo.png"));
        Apply(editor => editor.ExcludeItems([At("logo.png")], [], everyFile: false));

        // One file of the folder that stays out.
        Apply(editor => editor.IncludeItems([At("Old", "Deep", "Deep.cs")], [], everyFile: false));
        Assert.Equal([@"Old\Deep\Deep.cs", "Order.cs"], await FilesAsync());

        File.WriteAllText(ProjectPath, before);
        Apply(editor => editor.ExcludeItems([At("Main.xaml")], [At("Old")], everyFile: false));
        Apply(editor => editor.IncludeItems([At("Main.xaml")], [At("Old")], everyFile: false));
        Assert.Equal(all, await FilesAsync());
    }
}
