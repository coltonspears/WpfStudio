using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CounterApp;

public class OrderTests
{
    [Fact, Trait("Area", "Orders")]
    public void GuestLabel() => Assert.Equal("Guest", new OrderDesk().Label(null, 10));

    [Theory, InlineData(104), InlineData(225)]
    public void IncludesNumber(int id) => Assert.EndsWith(id.ToString(), new OrderDesk().Label("North", id));

    [Fact]
    public void CurrentRegion() => Assert.StartsWith("North", new OrderDesk().Current());
}

public static class Registration
{
    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<OrderDesk>();
        services.AddTransient<CounterViewModel>();
    }
}
