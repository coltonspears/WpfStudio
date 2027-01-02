using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Tests.Content;

/// <summary>
/// The files without code of the running extensions.
/// </summary>
public sealed class ExtensionFilesTests
{
    private const string Folder = @"C:\Extensions\Sample";

    [Fact]
    public void LibrariesWithCodeFixesCountAsAnalyzers()
    {
        var fix = new ApiUse("Microsoft.CodeAnalysis.Workspaces", "Microsoft.CodeAnalysis.CodeFixes.ExportCodeFixProviderAttribute", "", "", ApiUseKind.Type);
        var contents = new VsixContents
        {
            Manifest = new VsixManifest
            {
                Id = "Sample",
                Version = "1.0",
                DisplayName = "Sample",
                Assets = [new VsixAsset(VsixAsset.AnalyzerType, "Rules.dll"), new VsixAsset(VsixAsset.MefComponentType, @"lib\Fixes.dll")]
            },
            Assemblies =
            [
                new AssemblyUse("Rules", "", [], []) { Path = "Rules.dll" },
                new AssemblyUse("Fixes", "", [], [fix]) { Path = @"lib\Fixes.dll" },
                new AssemblyUse("Other", "", [], []) { Path = "Other.dll" }
            ]
        };
        var files = new ExtensionFiles(new WeakReferenceMessenger());

        files.Add(ExtensionIndex.Of(contents), Folder);

        Assert.Equal([$@"{Folder}\Rules.dll", $@"{Folder}\lib\Fixes.dll"], files.Analyzers);
    }
}
