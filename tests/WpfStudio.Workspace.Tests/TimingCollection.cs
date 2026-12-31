namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Tests that compare how long two pieces of code take. They run after all others and one at a time: while other tests keep
/// calling new code, the runtime puts off optimizing any more of it, so that code used here for the first time stays several
/// times slower than code that earlier tests have used.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Timing";
}
