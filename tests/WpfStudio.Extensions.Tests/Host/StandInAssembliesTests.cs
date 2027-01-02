using WpfStudio.Extensions.Host.Loading;

namespace WpfStudio.Extensions.Tests.Host;

public sealed class StandInAssembliesTests
{
    [Theory]
    [InlineData("Microsoft.VisualStudio.Shell.15.0", "Microsoft.VisualStudio.Shell.AsyncPackage")]
    [InlineData("Microsoft.VisualStudio.Shell.Framework", "Microsoft.VisualStudio.Shell.AsyncPackage")]
    [InlineData("Microsoft.VisualStudio.Interop", "Microsoft.VisualStudio.Shell.Interop.IVsSolution")]
    [InlineData("EnvDTE", "EnvDTE.DTE")]
    [InlineData("Microsoft.VisualStudio.Shell.Framework", "Microsoft.VisualStudio.VSConstants+UICONTEXT")]
    public void FindGivesTheTypesUnderTheNameAskedFor(string assembly, string type)
    {
        var found = new StandInAssemblies().Find(assembly);

        Assert.Equal(assembly, found?.GetName().Name);
        Assert.Equal(StandInAssemblies.Sources[0], found?.GetType(type, throwOnError: true)?.Assembly);
    }

    [Theory]
    [InlineData("System.Text.Json")]
    [InlineData("Microsoft.VisualStudio.Threading")]
    [InlineData("Community.VisualStudio.Toolkit")]
    public void FindLeavesOtherLibrariesAlone(string assembly) => Assert.Null(new StandInAssemblies().Find(assembly));
}
