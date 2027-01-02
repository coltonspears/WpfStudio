using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Extensions;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Shell.Tests;

public sealed class ExtensionSessionTests : IAsyncLifetime
{
    private readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("WpfStudio-Session-");
    private readonly ServiceProvider _services;

    public ExtensionSessionTests()
    {
        var services = new ServiceCollection().AddWpfStudio(new InlineDispatcher());
        services.Configure<StudioPaths>(paths => paths.DataDirectory = _data.FullName);
        _services = services.BuildServiceProvider();
    }

    private string Installed => _services.GetRequiredService<IOptions<ExtensionPaths>>().Value.Installed;

    private string Starting => Path.Combine(_services.GetRequiredService<IOptions<ExtensionHostOptions>>().Value.Data, "Starting");

    public async Task InitializeAsync()
    {
        InstalledExtension[] list =
        [
            new("Bad.Extension", "1.0", "Bad", "Somebody", "", "bad"),
            new("Good.Extension", "1.0", "Good", "Somebody", "", "good")
        ];
        foreach (var extension in list)
        {
            Directory.CreateDirectory(Path.Combine(Installed, extension.Folder));
        }

        await File.WriteAllTextAsync(Path.Combine(Installed, "extensions.json"), JsonSerializer.Serialize(list));
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        _data.Delete(recursive: true);
    }

    [Fact]
    public Task AnExtensionThatEndedTheProgramIsOffAtTheNextStart() => OnDispatcherAsync(async () =>
    {
        Directory.CreateDirectory(Starting);
        await File.WriteAllTextAsync(Path.Combine(Starting, "gone.txt"), "Bad.Extension");
        var store = _services.GetRequiredService<IExtensionStore>();

        await _services.GetRequiredService<ExtensionSession>().StartAsync(SessionMode.Safe);

        Assert.Equal([("Bad", false), ("Good", true)], store.Extensions.Select(extension => (extension.Name, extension.IsEnabled)));
        Assert.NotEmpty(store.Extensions[0].Trouble);
        Assert.Empty(store.Extensions[1].Trouble);
    });

    [Fact]
    public Task AStartAfterANormalEndTurnsNothingOff() => OnDispatcherAsync(async () =>
    {
        var store = _services.GetRequiredService<IExtensionStore>();

        await _services.GetRequiredService<ExtensionSession>().StartAsync(SessionMode.Safe);

        Assert.All(store.Extensions, extension => Assert.True(extension.IsEnabled));
    });
}
