using System.IO;
using System.Text.RegularExpressions;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

/// <summary>An icon that does not exist draws nothing and says nothing, so its name is checked here.</summary>
public sealed partial class IconNameTests
{
    [Fact]
    public void EveryIconThatMarkupNamesExists()
    {
        var root = FindRoot();
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
            foreach (Match match in IconName().Matches(File.ReadAllText(file)))
            {
                if (!Glyph.Exists(match.Groups["name"].Value)) missing.Add($"{Path.GetRelativePath(root, file)}: {match.Groups["name"].Value}");
            }
        }
        Assert.Empty(missing);
    }

    internal static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "WpfStudio.sln"))) return folder.FullName;
        }
        throw new InvalidOperationException("The repository was not found above the tests.");
    }

    [GeneratedRegex("(?:Ui\\.Icon=\"|<\\w+:Glyph [^>]*?\\bKind=\")(?<name>[A-Za-z]+)\"")]
    private static partial Regex IconName();
}
