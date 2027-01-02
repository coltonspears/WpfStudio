using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Templates;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Templates;

/// <summary>
/// The templates of extensions for new items and projects.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class ExtensionTemplatesTests(UiThread ui)
{
    [Fact]
    public Task ItemIsMadeWithItsWizard() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var templates = host.Get<IExtensionTemplates>();
        var template = templates.For("CSharp")[0];
        Assert.Equal(("Widget", "A widget with its parts", "Widget.cs", "Sample Templates"), (template.Name, template.Description, template.DefaultName, template.Source));

        var made = await templates.MakeItemAsync(template, host.Workspace.PathOf("App", "App.csproj"), host.Workspace.PathOf("App", "Parts"), "My wheel.cs");

        Assert.Equal([host.Workspace.PathOf("App", "Parts", "My wheel.cs"), host.Workspace.PathOf("App", "Parts", "My wheel.Parts.cs")], made);
        Assert.Equal("namespace Own;\r\n// new\r\nclass My_wheel { /* blue $unknown$ */ }", await File.ReadAllTextAsync(made[0]));
        Assert.Equal("class My_wheelParts; // My wheel.Parts", await File.ReadAllTextAsync(made[1]));
        Assert.Equal(["AsNewItem in 2 projects True", "item My wheel.cs", "item My wheel.Parts.cs", "open My wheel.cs", "finished"], Calls());
        Assert.Equal(made[0], host.Get<IIdeDocuments>().Active?.Path);
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task NothingIsMadeWhenTheWizardIsCalledOff() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var templates = host.Get<IExtensionTemplates>();

        var made = await templates.MakeItemAsync(templates.For("CSharp")[0], host.Workspace.PathOf("App", "App.csproj"), host.Workspace.PathOf("App"), "Cancel.cs");

        Assert.Empty(made);
        Assert.False(File.Exists(host.Workspace.PathOf("App", "Cancel.cs")));
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task FilesThatExistAreKept() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var templates = host.Get<IExtensionTemplates>();
        var before = await File.ReadAllTextAsync(host.Workspace.PathOf("App", "Notes.cs"));

        await Assert.ThrowsAsync<IOException>(() => templates.MakeItemAsync(templates.For("CSharp")[0], host.Workspace.PathOf("App", "App.csproj"), host.Workspace.PathOf("App"), "Notes.cs"));

        Assert.Equal(before, await File.ReadAllTextAsync(host.Workspace.PathOf("App", "Notes.cs")));
        Assert.False(File.Exists(host.Workspace.PathOf("App", "Notes.Parts.cs")));
    });

    [Fact]
    public Task GroupMakesEachOfItsProjects() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var templates = host.Get<IExtensionTemplates>();
        var group = templates.For("CSharp").Single(template => template.Kind == TemplateKind.ProjectGroup);

        var made = await templates.MakeProjectAsync(group, host.Workspace.PathOf("Shop"), "Shop");

        Assert.Equal([host.Workspace.PathOf("Shop", "Shop", "Shop.csproj"), host.Workspace.PathOf("Shop", "Shop.Tests", "Shop.Tests.csproj")], made);
        Assert.Equal(made, host.Workspace.Added);
        Assert.Equal("<Project Sdk=\"Microsoft.NET.Sdk\"><!-- Shop --></Project>", await File.ReadAllTextAsync(made[1]));
        Assert.Equal("namespace Shop.Tests; // Hello from Shop.Tests", await File.ReadAllTextAsync(host.Workspace.PathOf("Shop", "Shop.Tests", "Program.cs")));
        Assert.Equal("$projectname$", await File.ReadAllTextAsync(host.Workspace.PathOf("Shop", "Shop", "Words", "plain.txt")));
        Assert.Equal(host.Workspace.PathOf("Shop", "Shop.Tests", "Program.cs"), host.Get<IIdeDocuments>().Active?.Path);
    });

    [Fact]
    public Task PackagesUseTemplatesThroughTheAutomationModel() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var solution = (EnvDTE80.Solution2)host.Service<SDTE, EnvDTE.DTE>().Solution;

        var item = solution.Projects.Item(1).ProjectItems.AddFromTemplate(solution.GetProjectItemTemplate("Widget.zip", "CSharp"), "Gear.cs");
        var project = solution.AddFromTemplate(solution.GetProjectTemplate("Tool", "CSharp"), host.Workspace.PathOf("Saw"), "Saw");

        Assert.Equal("Gear.cs", item.Name);
        Assert.Equal("Saw", project.Name);
        Assert.Throws<FileNotFoundException>(() => solution.GetProjectTemplate("Nothing", "CSharp"));
    });

    private static async Task<RunningHost> StartAsync()
    {
        var host = await RunningHost.StartAsync();
        await host.InstallAsync("Templates.vsix", TemplatePackage.Write);
        host.Workspace.Show("Notes.cs");

        return host;
    }

    private static List<string> Calls()
    {
        // Each host loads the library anew, and this is the one of the host that runs now.
        var wizard = AppDomain.CurrentDomain
            .GetAssemblies()
            .Last(library => library.GetName().Name == "SampleTemplates")
            .GetType("SampleTemplates.Wizard");

        return Assert.IsType<List<string>>(wizard?.GetProperty("Calls")?.GetValue(null));
    }
}
