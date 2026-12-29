using WpfStudio.App.Tests;
using Xunit.Abstractions;

// The tests open windows. The keyboard focus, the active window and the one Application of the process belong to one test at a time,
// and a control looks its resources up in that Application whatever thread it is on.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
[assembly: TestCollectionOrderer("WpfStudio.App.Tests." + nameof(ShellLast), "WpfStudio.App.Tests")]

namespace WpfStudio.App.Tests;

/// <summary>
/// Runs the test of the whole window after all others. It makes an Application and shuts it down, and WPF loads no view and opens no
/// window in a process whose Application is gone.
/// </summary>
public sealed class ShellLast : ITestCollectionOrderer
{
    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        testCollections.OrderBy(collection => collection.DisplayName.EndsWith("." + nameof(ShellSmokeTests), StringComparison.Ordinal));
}
