using WpfStudio.Extensions.Host.Loading;

namespace WpfStudio.Extensions.Tests.Loading;

/// <summary>
/// Which libraries belong to .NET itself, also where WpfStudio brings .NET along.
/// </summary>
public sealed class RuntimeLibrariesTests
{
    [Fact]
    public void NamesInAreThoseOfTheRuntimePacks()
    {
        var names = RuntimeLibraries.NamesIn("""
            {
              "targets": {
                ".NETCoreApp,Version=v10.0/win-x64": {
                  "WpfStudio.App/1.0.0": { "runtime": { "WpfStudio.dll": {} } },
                  "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.0": { "runtime": { "System.Memory.dll": {}, "System.Text.Json.dll": {} } },
                  "runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.0": { "runtime": { "WindowsBase.dll": {} }, "native": { "wpfgfx_cor3.dll": {} } },
                  "Newtonsoft.Json/13.0.3": { "runtime": { "lib/net6.0/Newtonsoft.Json.dll": {} } }
                }
              }
            }
            """u8.ToArray());

        Assert.Equal(["System.Memory", "System.Text.Json", "WindowsBase"], names);
    }

    [Fact]
    public void NamesInSkipsAPackWithoutLibraries() =>
        Assert.Empty(RuntimeLibraries.NamesIn("""{ "targets": { "net": { "Microsoft.NETCore.App.Runtime.win-x64/10.0.0": {} } } }"""u8.ToArray()));

    [Theory]
    [InlineData("System.Collections.Immutable", true)]
    [InlineData("PresentationFramework", true)]
    [InlineData("Microsoft.VisualStudio.Threading", true)]
    [InlineData("AvalonDock", false)]
    public void ListOfThisProcessHasThePartsOfNet(string name, bool isShared) => Assert.Equal(isShared, PlatformLibraries.IsShared(name));
}
