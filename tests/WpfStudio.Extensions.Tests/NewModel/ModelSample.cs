using System.Reflection;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.NewModel;

/// <summary>
/// The sample extension of the newer model, as a test sees it.
/// </summary>
/// <param name="host">The host that runs it.</param>
internal sealed class ModelSample(RunningHost host)
{
    private const string Name = "Sample Model";

    // A test before this one may have left its own copy of the library behind.
    private readonly Assembly _library = AppDomain.CurrentDomain.GetAssemblies().Last(library => library.GetName().Name == "SampleModel");

    /// <summary>
    /// What it noted.
    /// </summary>
    public IReadOnlyList<string> Seen
    {
        get
        {
            var seen = (List<string>)(_library.GetType("SampleModel.Counter", throwOnError: true)?.GetProperty("Seen")?.GetValue(null) ?? new List<string>());
            lock (seen)
            {
                return [.. seen];
            }
        }
    }

    /// <summary>
    /// What it adds to the window.
    /// </summary>
    public IReadOnlyList<ContributedCommand> Commands => [.. host.Get<IContributionRegistry>().Commands.Where(command => command.Owner == Name)];

    /// <summary>
    /// Waits for the sample to have started.
    /// </summary>
    /// <param name="host">The host that runs it.</param>
    public static async Task<ModelSample> StartAsync(RunningHost host)
    {
        await host.InstallAsync("Model.vsix", SampleExtension.WriteModel);
        await WaitAsync(() => host.Get<IContributionRegistry>().Commands.Any(command => command.Owner == Name));

        return new ModelSample(host);
    }

    /// <summary>
    /// Waits until something has happened in the background.
    /// </summary>
    /// <param name="isDone">Whether it has.</param>
    public static async Task WaitAsync(Func<bool> isDone)
    {
        for (var turn = 0; turn < 500 && !isDone(); turn++)
        {
            await Task.Delay(20);
        }

        Assert.True(isDone());
    }

    /// <summary>
    /// Finds a command by the name of its class.
    /// </summary>
    /// <param name="type">The name.</param>
    public ContributedCommand Command(string type) => Commands.Single(command => command.Id.EndsWith($".{type}", StringComparison.Ordinal));

    /// <summary>
    /// Waits until the sample has noted something.
    /// </summary>
    /// <param name="text">What it notes.</param>
    public async Task WaitForAsync(string text)
    {
        for (var turn = 0; turn < 500 && !Seen.Contains(text); turn++)
        {
            await Task.Delay(20);
        }

        Assert.Contains(text, Seen);
    }

    /// <summary>
    /// Sets where its language server is.
    /// </summary>
    /// <param name="connect">Opens the connection.</param>
    public void Connect(Func<Stream> connect) => _library.GetType("SampleModel.SampleServer", throwOnError: true)?.GetProperty("Connect")?.SetValue(null, connect);
}
