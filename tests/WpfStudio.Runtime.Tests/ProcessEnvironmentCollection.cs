namespace WpfStudio.Runtime.Tests;

/// <summary>
/// Tests that change this process's PATH or current directory. A test that starts <c>dotnet</c> meanwhile does not find it,
/// so these run on their own after the other classes.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    public const string Name = "Process environment";
}
