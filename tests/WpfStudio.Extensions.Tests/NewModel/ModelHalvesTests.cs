using System.Reflection;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.NewModel;

/// <summary>
/// Extensions with one half in Visual Studio's own process and one outside, which call each other.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class ModelHalvesTests(UiThread ui)
{
    [Fact]
    public Task HalvesCallEachOther() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        await host.InstallAsync("Halves.vsix", SampleExtension.WriteHalves);
        await ModelSample.WaitAsync(() => host.Troubles.Count > 0 || Shown().Count > 0);

        Assert.Empty(host.Troubles);
        Assert.Equal(["Hello, Ada"], Shown());
    });

    private static List<string> Shown()
    {
        var library = AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(library => library.GetName().Name == "SampleHalfInside");
        var texts = library?
            .GetType("SampleHalves.ShownText", throwOnError: true)?
            .GetProperty("Texts", BindingFlags.Static | BindingFlags.Public)?
            .GetValue(null) as List<string> ?? [];
        lock (texts)
        {
            return [.. texts];
        }
    }
}
