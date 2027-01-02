using Microsoft.ServiceHub.Framework;
using WpfStudio.Extensions.Host.Brokered;

namespace WpfStudio.Extensions.Tests.Brokered;

/// <summary>
/// Services that extensions offer to each other.
/// </summary>
public sealed class BrokeredServicesTests
{
    private readonly BrokeredServices _services = new();

    [Fact]
    public async Task ServiceIsFoundByItsName()
    {
        var counter = new PlainCounter();
        Offer(counter, "1.0");

        Assert.Same(counter, await _services.GetProxyAsync<IPlainCounter>(Named("1.0")));
    }

    [Fact]
    public async Task ServiceWithoutAVersionAnswersForAll()
    {
        Offer(new PlainCounter(), version: null);

        Assert.NotNull(await _services.GetProxyAsync<IPlainCounter>(Named("2.0")));
    }

    [Theory]
    [InlineData("2.0")]
    [InlineData(null)]
    public async Task UnknownServiceIsNull(string? version)
    {
        Offer(new PlainCounter(), "1.0");

        Assert.Null(await _services.GetProxyAsync<IPlainCounter>(Named(version)));
    }

    [Fact]
    public async Task ServiceIsGoneWhenItIsTakenBack()
    {
        var offer = Offer(new PlainCounter(), "1.0");

        offer.Dispose();

        Assert.Null(await _services.GetProxyAsync<IPlainCounter>(Named("1.0")));
    }

    [Fact]
    public void ServiceIsOfferedOnce()
    {
        Offer(new PlainCounter(), "1.0");

        Assert.Throws<InvalidOperationException>(() => Offer(new PlainCounter(), "1.0"));
    }

    [Fact]
    public void ChangesAreTold()
    {
        var told = new List<string>();
        _services.AvailabilityChanged += (_, args) => told.AddRange(args.ImpactedServices.Select(service => service.ToString()));

        Offer(new PlainCounter(), "1.0").Dispose();

        Assert.Equal(["Counter (1.0)", "Counter (1.0)"], told);
    }

    [Fact]
    public async Task ServiceThatCannotBeMadeSaysWhy()
    {
        _services.Proffer(Named("1.0"), (_, _, _, _) => throw new InvalidOperationException("No paper."));

        var error = await Assert.ThrowsAsync<ServiceCompositionException>(async () => await _services.GetProxyAsync<IPlainCounter>(Named("1.0")));

        Assert.Contains("No paper.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PromisedServiceIsStarted()
    {
        var starts = 0;
        _services.Promise(Named("1.0").Moniker, () =>
        {
            starts++;
            Offer(new PlainCounter(), "1.0");

            return Task.CompletedTask;
        });

        Assert.NotNull(await _services.GetProxyAsync<IPlainCounter>(Named("1.0")));
        Assert.NotNull(await _services.GetProxyAsync<IPlainCounter>(Named("1.0")));
        Assert.Equal(1, starts);
    }

    [Fact]
    public async Task PromiseThatIsNotKeptIsNull()
    {
        _services.Promise(Named("1.0").Moniker, () => Task.CompletedTask);

        Assert.Null(await _services.GetProxyAsync<IPlainCounter>(Named("1.0")));
    }

    private static ServiceJsonRpcDescriptor Named(string? version) =>
        new(
            new ServiceMoniker("Counter", version is null ? null : new Version(version)),
            ServiceJsonRpcDescriptor.Formatters.UTF8,
            ServiceJsonRpcDescriptor.MessageDelimiters.HttpLikeHeaders);

    private IDisposable Offer(PlainCounter counter, string? version) => _services.Proffer(Named(version), (_, _, _, _) => ValueTask.FromResult<object?>(counter));
}
