using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace WpfStudio.Workspace;

/// <summary>How a registration call treats the registrations before it.</summary>
internal enum DiRegistrationMode { Add, TryAdd, TryAddEnumerable, Replace, RemoveAll }

/// <summary>
/// A keyed service's key. <paramref name="Identity"/> is its type and constant value, null when the key is not a constant and so cannot
/// be compared; <paramref name="Any"/> is <c>KeyedService.AnyKey</c>, which answers every key.
/// </summary>
internal sealed record DiRegistrationKeyInfo(string Text, string? Identity, bool Any = false)
{
    public string Group => Identity ?? "?" + Text;
}

/// <summary>
/// One registration call as written on its line, before it is placed among the others of its collection. Its types can still name a
/// generic helper's type parameters, which the helper's caller fills in.
/// </summary>
internal sealed class DiRegistrationCall
{
    public required string Method { get; init; }
    public DiRegistrationMode Mode { get; init; }
    public ITypeSymbol? Service { get; init; }
    public ITypeSymbol? Implementation { get; init; }
    public required string Kind { get; init; }
    public string? Lifetime { get; init; }
    public DiRegistrationKeyInfo? Key { get; init; }
    /// <summary>What a factory, instance, scanning call or helper is, in words.</summary>
    public string? Text { get; init; }
    /// <summary>A typed HTTP client, whose HttpClient the client factory gives it.</summary>
    public bool TypedHttpClient { get; init; }
    /// <summary>A scanning call or helper that may register the solution's own types, which the missing-registration check then cannot rule out.</summary>
    public bool CoversSource { get; init; }
    public required Location Location { get; init; }
}

/// <summary>A call into one of the solution's own methods that receives the collection, whose registrations then count here.</summary>
internal sealed record DiRegistrationFollow(string TargetPath, int TargetStart, ImmutableArray<ITypeSymbol> TypeArguments, Location Location, string Name);

/// <summary>A method (or the top-level statements) whose calls register services, in the order they run.</summary>
internal sealed class DiRegistrationUnit(string path, int start, string name, Project project)
{
    public string Path { get; } = path;
    public int Start { get; } = start;
    public string Name { get; } = name;
    public Project Project { get; } = project;
    /// <summary>Registration calls (<see cref="DiRegistrationCall"/>) and calls into helpers (<see cref="DiRegistrationFollow"/>) by position.</summary>
    public List<(int Position, object Event)> Events { get; } = [];
    public (string, int) Id => (Path, Start);
}

/// <summary>A registration as one collection receives it: its call, with a generic helper's type arguments filled in, and the helpers it came through.</summary>
internal sealed class DiRegistrationPlaced
{
    public required DiRegistrationCall Call { get; init; }
    public ITypeSymbol? Service { get; init; }
    public ITypeSymbol? Implementation { get; init; }
    public required ImmutableList<DiRegistrationFollow> Through { get; init; }
    public required DiRegistrationUnit Root { get; init; }
    public int Order { get; set; }
    public string Role { get; set; } = "";
    public int Id { get; set; }
    public string ServiceKey => Service is null ? "" : DiRegistrationTypes.Key(Service);
    public string? ImplementationKey => Implementation is null ? null : DiRegistrationTypes.Key(Implementation);
    public string KeyGroup => Call.Key?.Group ?? "";
    public bool Active => Role is not (Contracts.DiRegistrationRoles.Ignored or Contracts.DiRegistrationRoles.Removed or Contracts.DiRegistrationRoles.Unknown);
}

/// <summary>A place that asks for a service, as found in the source.</summary>
internal sealed record DiRegistrationFoundUse(ITypeSymbol Type, string Kind, string Display, Location Location, DiRegistrationKeyInfo? Key, IMethodSymbol? Through = null);
