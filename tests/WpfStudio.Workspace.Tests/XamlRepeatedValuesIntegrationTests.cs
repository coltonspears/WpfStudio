using System.Security.Cryptography;
using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>The repeated-values search, its edit and the caret's offers through a real language worker.</summary>
public sealed class XamlRepeatedValuesIntegrationTests
{
    private const string Presentation = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static readonly string View = $"""
        <Window x:Class="Fixture.MainWindow" {Presentation}>
            <Window.Resources>
                <Thickness x:Key="Gap">6</Thickness>
            </Window.Resources>
            <StackPanel>
                <Border Background="#2D2D30" Margin="6" />
                <Border Background="#2d2d30" Margin="6,6" />
                <Border Margin="6" />
                <Border Margin="6 6 6 6" />
            </StackPanel>
        </Window>
        """;

    [Fact]
    public async Task FindsRepeatedValuesEditsThemAndOffersTheResourceAtTheCaret()
    {
        string directory = Path.Combine(Path.GetTempPath(), "WpfStudio-XamlRepeated-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string project = Path.Combine(directory, "App.csproj");
        string view = Path.Combine(directory, "MainWindow.xaml");
        string app = Path.Combine(directory, "App.xaml");
        await File.WriteAllTextAsync(project, "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>WinExe</OutputType></PropertyGroup><ItemGroup><None Include='*.xaml' /></ItemGroup></Project>");
        await File.WriteAllTextAsync(view, View);
        await File.WriteAllTextAsync(app, $"<Application x:Class=\"Fixture.App\" {Presentation}><Application.Resources><SolidColorBrush x:Key=\"PanelBackground\" Color=\"#FF2D2D30\"/></Application.Resources></Application>");
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await using var client = new WorkspaceClient();
        var loaded = await client.LoadAsync(new(project));
        Assert.DoesNotContain(loaded.Issues, issue => issue.Severity == "Error");

        var result = await client.FindXamlRepeatedValuesAsync(new(4, []));
        Assert.True(result.Accepted, result.Status);
        Assert.Equal((4, 2, 1), (result.Generation, result.XamlFiles, result.Projects));
        var color = Assert.Single(result.Groups, group => group.Kind == XamlRepeatedValueKinds.Color);
        Assert.Equal(("PanelBackground", 2), (color.ResourceKey, color.Occurrences.Count));
        var gap = Assert.Single(result.Groups, group => group.Kind == XamlRepeatedValueKinds.Thickness);
        Assert.Equal(("Gap", 4), (gap.ResourceKey, gap.Occurrences.Count));
        Assert.All(gap.Occurrences, occurrence => Assert.Equal(Hash(View), occurrence.TextHash));

        var edit = await client.EditXamlRepeatedValuesAsync(new(color, [0, 1], color.Targets[0].Id, null, false, []));
        Assert.Null(edit.Error);
        var document = Assert.Single(edit.Edit!.Documents);
        Assert.Equal((Hash(View), 0L), (document.ExpectedTextHash, document.Version));
        Assert.Equal(2, XamlRefactorings.ApplyEdits(View, document.Edits).Split("{StaticResource PanelBackground}").Length - 1);

        // An open, unsaved buffer stands in for the file, and the edit is computed against it.
        string edited = View.Replace("<Border Margin=\"6\" />", "<Border Margin=\"6\" Padding=\"6\" />", StringComparison.Ordinal);
        var open = await client.FindXamlRepeatedValuesAsync(new(5, [new(view, edited, 3)]));
        var openGap = Assert.Single(open.Groups, group => group.Kind == XamlRepeatedValueKinds.Thickness);
        Assert.Equal(5, openGap.Occurrences.Count);
        var openEdit = await client.EditXamlRepeatedValuesAsync(new(openGap, [.. Enumerable.Range(0, 5)], openGap.Targets[0].Id, null, false, [new(view, edited, 3)]));
        Assert.Equal(3L, Assert.Single(openEdit.Edit!.Documents).Version);
        Assert.Contains("changed since the search", (await client.EditXamlRepeatedValuesAsync(new(openGap, [0], openGap.Targets[0].Id, null, false, []))).Error);

        // At the caret on a margin, the resource in reach and, after the search, every place that can use it.
        int caret = edited.IndexOf("Margin=\"6,6\"", StringComparison.Ordinal) + "Margin=\"".Length;
        var offers = await client.GetXamlRefactoringsAsync(new(new XamlCompletionRequest(view, edited, caret, 3, project)));
        Assert.Contains(offers, offer => offer.Title == "Use resource 'Gap'");
        Assert.Contains(offers, offer => offer.Title == "Use resource 'Gap' everywhere (5)");
        var applied = await client.ApplyXamlRefactoringAsync(new(new XamlCompletionRequest(view, edited, caret, 3, project), Kind: XamlRepeatedValueKinds.UseResourcePrefix + "Gap"));
        Assert.Contains("Margin=\"{StaticResource Gap}\"", XamlRefactorings.ApplyEdits(edited, Assert.Single(applied.Edit!.Documents).Edits));
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
