using WpfStudio.App.Features.Workbench;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Shell.Tests;

public sealed partial class SolutionExplorerFileOperationsTests
{
    private static readonly ExtensionTemplate WidgetTemplate = new() { File = @"C:\widget.vstemplate", Kind = TemplateKind.Item, Name = "Widget", Source = "Sample", DefaultName = "Widget.cs" };

    private static readonly ExtensionTemplate GameTemplate = new() { File = @"C:\game.vstemplate", Kind = TemplateKind.Project, Name = "Game", Source = "Sample" };

    [Fact]
    public async Task AnItemTemplateOfAnExtensionStandsInTheFormAndMakesItsFile()
    {
        var (explorer, host) = Open(true, SdkProject, "Models/Order.cs");
        var templates = new MadeTemplates(At("Shop", "Models", "Widget1.cs"));
        explorer.OfferedTemplates.Source = templates;
        Select(explorer, At("Shop", "Models"));

        await explorer.AddItemCommand.ExecuteAsync("Class");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.SelectedKind = form.Kinds.Single(kind => kind.Template == WidgetTemplate);
        Assert.Equal("Widget1.cs", form.Name);
        await form.AcceptCommand.ExecuteAsync(null);

        Assert.Equal($"Widget|{At("Shop", "Shop.csproj")}|{At("Shop", "Models")}|Widget1.cs", templates.Asked);
        Assert.Null(explorer.Form);
        Assert.NotNull(Find(explorer.Nodes, At("Shop", "Models", "Widget1.cs")));
        Assert.Contains("Added Widget1.cs", host.Changed);
    }

    [Fact]
    public async Task AProjectTemplateOfAnExtensionIsMadeByTheExtensionAndNotByDotNet()
    {
        var (explorer, host) = Open(true, SdkProject, "Models/Order.cs");
        var templates = new MadeTemplates(At("Chess", "Chess.csproj"));
        explorer.OfferedTemplates.Source = templates;

        await explorer.AddNewProjectCommand.ExecuteAsync(null);
        var form = Assert.IsType<NewProjectForm>(explorer.Form);
        form.SelectedTemplate = form.Templates.OfType<ExtensionProjectTemplate>().Single();
        form.Name = "Chess";
        await form.AcceptCommand.ExecuteAsync(null);

        Assert.Equal($"Game|{At("Chess")}|Chess", templates.Asked);
        Assert.Null(explorer.Form);
        Assert.DoesNotContain(host.DotNetRuns, run => run.Contains("Chess"));
    }

    // Makes the file that a test names, whatever is asked of it.
    private sealed class MadeTemplates(string made) : IExtensionTemplates
    {
        public string Asked { get; private set; } = "";

        public IReadOnlyList<ExtensionTemplate> For(string language) => [WidgetTemplate, GameTemplate];

        public ExtensionTemplate? At(string file) => null;

        public Task<IReadOnlyList<string>> MakeItemAsync(ExtensionTemplate template, string project, string folder, string name) =>
            MakeAsync($"{template.Name}|{project}|{folder}|{name}");

        public Task<IReadOnlyList<string>> MakeProjectAsync(ExtensionTemplate template, string folder, string name) =>
            MakeAsync($"{template.Name}|{folder}|{name}");

        private async Task<IReadOnlyList<string>> MakeAsync(string asked)
        {
            Asked = asked;
            Directory.CreateDirectory(Path.GetDirectoryName(made) ?? "");
            await File.WriteAllTextAsync(made, "");

            return [made];
        }
    }
}
