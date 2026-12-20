using System.Diagnostics;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Member refactorings through the language worker, against a real restored class library loaded through MSBuild.</summary>
public sealed class MemberRefactoringWorkerTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-MemberRefactorings-" + Guid.NewGuid().ToString("N"));
    private string Project => Path.Combine(_directory, "Library.csproj");
    private string Source => Path.Combine(_directory, "Orders.cs");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Source, "namespace Shop;\n");
        using var restore = Process.Start(new ProcessStartInfo("dotnet", "restore --nologo -v q") { WorkingDirectory = _directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await restore.WaitForExitAsync();
        Assert.Equal(0, restore.ExitCode);
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task OffersAndComputesAMemberRefactoringAsAReviewedEdit()
    {
        await using var engine = new WorkspaceClient();
        await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        var text = "namespace Shop;\n\npublic class OrderStore\n{\n    public string Name { get; set; } = \"\";\n    public void Save() { }\n}\n";
        Assert.True((await engine.UpdateDocumentAsync(new(Source, text, 1, Analyze: false))).Accepted);
        var caret = text.IndexOf("OrderStore", StringComparison.Ordinal) + 2;

        var listed = await engine.GetMemberRefactoringsAsync(new(Source, caret, 1));
        Assert.Equal(1, listed.Version);
        var extract = Assert.Single(listed.Offers, offer => offer.Kind == MemberRefactoringKinds.ExtractInterface);
        Assert.Equal("IOrderStore", extract.SuggestedName);
        Assert.Contains(listed.Offers, offer => offer.Kind == MemberRefactoringKinds.Constructor);

        var edit = await engine.ApplyMemberRefactoringAsync(new(Source, caret, 1, extract.Kind, [.. extract.Members.Select(member => member.Id)],
            [MemberRefactoringOptions.NewFile], "IOrderStore"));
        var changed = Assert.Single(edit.Documents, document => !document.Create);
        Assert.Equal(1, changed.Version);
        Assert.NotNull(changed.ExpectedTextHash);
        Assert.Contains("public class OrderStore : IOrderStore", Apply(text, changed.Edits), StringComparison.Ordinal);
        var created = Assert.Single(edit.Documents, document => document.Create);
        Assert.Equal(Path.Combine(_directory, "IOrderStore.cs"), created.Path, ignoreCase: true);
        Assert.Contains("void Save();", Apply("", created.Edits), StringComparison.Ordinal);
        Assert.DoesNotContain(edit.Warnings, warning => warning.Contains("error", StringComparison.Ordinal));

        // A refusal says what to change; a newer buffer is refused as stale.
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => engine.ApplyMemberRefactoringAsync(new(Source, caret, 1, extract.Kind, [], [], "IOrderStore")));
        Assert.Contains("Choose at least one member", refused.Message, StringComparison.Ordinal);
        await engine.UpdateDocumentAsync(new(Source, text + " ", 2, Analyze: false));
        await Assert.ThrowsAnyAsync<Exception>(() => engine.GetMemberRefactoringsAsync(new(Source, caret, 1)));
    }

    [Fact]
    public async Task TheLightBulbProbeFindsQuickActionsOutsideMemberDeclarations()
    {
        await using var engine = new WorkspaceClient();
        await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        var text = "namespace Shop;\n\npublic class Report\n{\n    public void Write() { var text = new StringBuilderX(); }\n}\n";
        Assert.True((await engine.UpdateDocumentAsync(new(Source, text, 1, Analyze: false))).Accepted);
        var caret = text.IndexOf("StringBuilderX", StringComparison.Ordinal) + 3;
        // Ctrl+.'s own budget: this asserts what the probe finds, not how fast.
        var probed = await engine.GetMemberRefactoringsAsync(new(Source, caret, 1, QuickActionProbeMilliseconds: 8000));
        Assert.Empty(probed.Offers);
        Assert.True(probed.HasQuickActions);
        Assert.True(probed.HasFixes);
        var unprobed = await engine.GetMemberRefactoringsAsync(new(Source, caret, 1));
        Assert.False(unprobed.HasQuickActions);
    }

    private static string Apply(string text, IReadOnlyList<TextEdit> edits)
    {
        foreach (var edit in edits.OrderByDescending(edit => edit.Start)) text = text[..edit.Start] + edit.NewText + text[(edit.Start + edit.Length)..];
        return text;
    }
}
