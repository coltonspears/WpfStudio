using WpfStudio.Core.Packages;

namespace WpfStudio.App.Features.Packages;

/// <summary>What one source answered to a search: its packages, and why it could not answer when it could not.</summary>
public sealed record PackageFeedAnswer(IReadOnlyList<PackageSearchItem> Items, PackageFeedProblem? Problem);

/// <summary>A nuget.config a new source can be saved to; <paramref name="Exists"/> false for the file that is written when it is first used.</summary>
public sealed record PackageFeedTarget(string Label, string Path, bool Exists)
{
    public override string ToString() => Label;
}

/// <param name="Problem">Why the list could not be read, for the pane; null when it was.</param>
public sealed record PackageFeedSourceList(IReadOnlyList<PackageFeedSource> Sources, PackageFeedConfigChain Config, IReadOnlyList<PackageFeedTarget> Targets, string? Problem)
{
    public static PackageFeedSourceList Empty { get; } = new([], PackageFeedConfigChain.Empty, [], null);
}

public enum PackageFeedChangeKind { Add, Enable, Disable, Remove }

/// <summary>
/// One change to the sources. It never holds a password: that is passed beside it to the service, so that this record (and its
/// ToString) can be logged or shown safely.
/// </summary>
/// <param name="ConfigFile">The nuget.config to change; null lets the SDK choose.</param>
public sealed record PackageFeedChange(PackageFeedChangeKind Kind, string Name, string? ConfigFile, string? Address = null, string? UserName = null)
{
    public IReadOnlyList<string> Arguments(string? password) => Kind switch
    {
        PackageFeedChangeKind.Add => PackageFeedCommand.Add(Name, Address ?? "", ConfigFile, UserName, password),
        PackageFeedChangeKind.Enable => PackageFeedCommand.Enable(Name, ConfigFile),
        PackageFeedChangeKind.Disable => PackageFeedCommand.Disable(Name, ConfigFile),
        _ => PackageFeedCommand.Remove(Name, ConfigFile),
    };
}

/// <summary>A source's problem as the Browse tab lists it under the results.</summary>
public sealed record PackageFeedProblemRow(string Source, string Sentence, string? Detail)
{
    public string Text => $"{Source}: {Sentence}";
    public string ToolTip => Detail ?? Sentence;
}
