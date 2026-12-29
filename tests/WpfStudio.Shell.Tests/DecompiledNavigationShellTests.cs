using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// F12 on a framework method opens its decompiled code in a read-only tab and continues from there, and Back returns along the way.
/// Only this class sets WPFSTUDIO_DECOMPILED_SOURCES; its folder ends in WpfStudio/GeneratedSources, as the real one does, which is
/// what makes the editor open the files read-only.
/// </summary>
public sealed class DecompiledNavigationShellTests : IDisposable
{
    private const string UseText = "using System.Linq;\nnamespace App;\npublic static class Use\n{\n    public static int Positive(int[] items) => items.Where(item => item > 0).Count();\n}\n";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-DecompiledShell-" + Guid.NewGuid().ToString("N"));
    private readonly string? _previous = Environment.GetEnvironmentVariable("WPFSTUDIO_DECOMPILED_SOURCES");
    private string Cache => Path.Combine(_root, "WpfStudio", "GeneratedSources", "decompiled");

    public DecompiledNavigationShellTests() => Environment.SetEnvironmentVariable("WPFSTUDIO_DECOMPILED_SOURCES", Cache);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("WPFSTUDIO_DECOMPILED_SOURCES", _previous);
        if (!Directory.Exists(_root)) return;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public async Task GoToDefinitionOnAFrameworkMethodOpensItsDecompiledCodeReadOnly()
    {
        await using var test = new ShellTestContext();
        var project = await test.CreateFileAsync("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        var use = Path.GetFullPath(await test.CreateFileAsync("App/Use.cs", UseText));
        Assert.Equal(0, (await new BuildService().RunAsync(new BuildRequest(project, BuildOperation.Restore))).ExitCode);
        await test.Workspace.LoadAsync(new LoadWorkspaceRequest(project));
        await test.Shell.OpenDocumentAsync(use);
        // The type of a variable, from its use, is decompiled as well.
        test.Shell.ActiveDocument!.State.CaretOffset = UseText.IndexOf("item > 0", StringComparison.Ordinal) + 1;
        await test.Shell.GoToTypeDefinitionCommand.ExecuteAsync(null);
        Assert.EndsWith("Int32 [decompiled].cs", test.Shell.ActiveDocument!.State.Path, StringComparison.Ordinal);
        await test.Shell.NavigateBackCommand.ExecuteAsync(null);

        test.Shell.ActiveDocument!.State.CaretOffset = UseText.IndexOf("Where", StringComparison.Ordinal) + 2;

        await test.Shell.GoToDefinitionCommand.ExecuteAsync(null);

        var enumerable = test.Shell.ActiveDocument!;
        Assert.StartsWith(Path.GetFullPath(Cache), enumerable.State.Path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("Enumerable [decompiled].cs", enumerable.State.Path, StringComparison.Ordinal);
        Assert.Contains("[decompiled]", enumerable.Title, StringComparison.Ordinal);
        Assert.True(enumerable.IsReadOnly);
        Assert.StartsWith("Where", enumerable.State.Content[enumerable.State.CaretOffset..], StringComparison.Ordinal);
        Assert.DoesNotContain("not available", enumerable.State.Content[..enumerable.State.Content.IndexOf("\n\n", StringComparison.Ordinal)], StringComparison.Ordinal);

        // Saving is refused as for any read-only document.
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Generated source snapshots are read-only", test.Shell.Status);

        // On from the decompiled file: the parameter's type is decompiled from the core library.
        var content = enumerable.State.Content;
        enumerable.State.CaretOffset = content.IndexOf("IEnumerable<TSource> source", enumerable.State.CaretOffset, StringComparison.Ordinal) + 2;
        await test.Shell.GoToDefinitionCommand.ExecuteAsync(null);
        Assert.EndsWith("IEnumerable [decompiled].cs", test.Shell.ActiveDocument!.State.Path, StringComparison.Ordinal);
        Assert.True(test.Shell.ActiveDocument.IsReadOnly);

        // Back retraces the way.
        await test.Shell.NavigateBackCommand.ExecuteAsync(null);
        Assert.Equal(enumerable.State.Path, test.Shell.ActiveDocument!.State.Path);
        await test.Shell.NavigateBackCommand.ExecuteAsync(null);
        Assert.Equal(use, Path.GetFullPath(test.Shell.ActiveDocument!.State.Path));
        Assert.Empty(test.Dialogs.Errors);
    }
}
