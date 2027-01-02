using WpfStudio.Extensions.Host.Loading;

namespace WpfStudio.Extensions.Tests.Loading;

/// <summary>
/// Where the code of an extension gets its libraries from.
/// </summary>
public sealed class ExtensionLoadContextTests
{
    [Fact]
    public void LibraryInAFolderWithinIsFound()
    {
        using var folder = new LibraryFolder();
        var file = folder.Add("tools/Words.dll", "1.0.0.0");

        Assert.Equal(file, Load(folder, "Words"), ignoreCase: true);
    }

    [Fact]
    public void LibraryBesideTheExtensionComesFirst()
    {
        using var folder = new LibraryFolder();
        folder.Add("tools/Words.dll", "1.0.0.0");
        var file = folder.Add("Words.dll", "2.0.0.0");

        Assert.Equal(file, Load(folder, "Words"), ignoreCase: true);
    }

    [Fact]
    public void PartOfNetIsNotTakenFromTheExtension()
    {
        using var folder = new LibraryFolder();
        folder.Add("System.Collections.Immutable.dll", "1.0.0.0");

        Assert.Equal(typeof(System.Collections.Immutable.ImmutableArray).Assembly.Location, Load(folder, "System.Collections.Immutable"));
    }

    private static string Load(LibraryFolder folder, string library)
    {
        var standIns = new StandInAssemblies();
        var context = new ExtensionLoadContext("words", "Words", [folder.Path], standIns, new ExtensionAssemblies(standIns));

        return context.LoadOwn(library).Location;
    }
}
