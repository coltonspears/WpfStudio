namespace WpfStudio.Contracts;

/// <summary>
/// An on-demand look at the solution's dependency-injection wiring. <paramref name="MaximumRegistrations"/> bounds the rows sent back,
/// and <paramref name="MaximumUses"/> the places that ask for a service.
/// </summary>
public sealed record DiRegistrationRequest(int MaximumRegistrations = 5000, int MaximumUses = 20000);

/// <summary>
/// The service registrations of the loaded solution, the places that ask for services, and what is wrong with the wiring.
/// <paramref name="Available"/> is false when nothing could be read; <paramref name="Status"/> then says why. <paramref name="Limits"/>
/// names what the finder could not see, such as registration by scanning. <paramref name="Projects"/> are the loaded C# projects.
/// </summary>
public sealed record DiRegistrationReport(bool Available, IReadOnlyList<DiRegistrationEntry> Registrations, IReadOnlyList<DiRegistrationUse> Uses,
    IReadOnlyList<DiRegistrationProblem> Problems, IReadOnlyList<DiRegistrationProject> Projects, IReadOnlyList<string> Limits,
    long ElapsedMilliseconds = 0, bool Truncated = false, string? Status = null);

public sealed record DiRegistrationProject(string Name, string ProjectPath);

/// <summary>
/// One registration as a collection of services receives it. <paramref name="Service"/> is the service type as C# writes it, and
/// <paramref name="ServiceKey"/> its identity (an open generic is written <c>IRepository&lt;&gt;</c>), which uses and parameters refer to.
/// <paramref name="Implementation"/> is the implementation type, or a description of a factory, instance or scanning call;
/// <paramref name="ImplementationKind"/> is one of <see cref="DiRegistrationKinds"/>. <paramref name="Lifetime"/> is Singleton, Scoped or
/// Transient, or null when it cannot be read. <paramref name="Key"/> is a keyed service's key as written. <paramref name="Role"/> is one of
/// <see cref="DiRegistrationRoles"/>, decided among the registrations of one service in one <paramref name="Composition"/>, the method whose
/// calls fill one collection, in the order they run. <paramref name="Through"/> are the calls into the solution's own helpers that led
/// to this line, outermost first. <paramref name="Parameters"/> are the constructor parameters of an implementation type.
/// </summary>
public sealed record DiRegistrationEntry(int Id, string Service, string ServiceKey, string Implementation, string ImplementationKind, string? Lifetime,
    string? Key, string Method, string Role, SourceLocation Location, IReadOnlyList<SourceLocation> Through, string Composition, int Order,
    string ProjectPath, string CompositionProjectPath, IReadOnlyList<DiRegistrationParameter> Parameters, string? ImplementationKey = null,
    SourceLocation? ImplementationLocation = null);

/// <summary>
/// A constructor parameter and what the container gives it. <paramref name="Status"/> is one of <see cref="DiRegistrationStatuses"/>;
/// <paramref name="Registrations"/> are the ids of the registrations that supply it, the one that wins last. <paramref name="Note"/>
/// says in words why it is supplied or why the finder cannot tell. <paramref name="IsList"/> marks an IEnumerable&lt;T&gt;, which gets every
/// registration of T.
/// </summary>
public sealed record DiRegistrationParameter(string Name, string Type, string ServiceKey, string Status, IReadOnlyList<int> Registrations,
    SourceLocation? Location = null, string? Note = null, string? Key = null, bool IsList = false);

/// <summary>
/// A place that asks for a service: a constructor parameter, a GetService call, a keyed parameter or a generic call that resolves its
/// type argument. <paramref name="Kind"/> is one of <see cref="DiRegistrationUseKinds"/>; <paramref name="Display"/> is what to show.
/// </summary>
public sealed record DiRegistrationUse(string ServiceKey, string Kind, string Display, SourceLocation Location, string? Key = null);

/// <summary>
/// Something wrong with the wiring. <paramref name="Kind"/> is one of <see cref="DiRegistrationProblemKinds"/>, <paramref name="Message"/>
/// says why in plain words, <paramref name="Location"/> is where it shows and <paramref name="Other"/> the other end, such as the
/// registration a missing parameter belongs to. <paramref name="Registration"/> is the id of the registration concerned, if any.
/// </summary>
public sealed record DiRegistrationProblem(string Kind, string Service, string Message, SourceLocation Location, SourceLocation? Other = null,
    int? Registration = null);

/// <summary>What a registration's implementation is.</summary>
public static class DiRegistrationKinds
{
    public const string Type = "Type", Factory = "Factory", Instance = "Instance", OpenGeneric = "OpenGeneric", Scanning = "Scanning", Helper = "Helper";
}

/// <summary>What a registration does among the others of its service.</summary>
public static class DiRegistrationRoles
{
    /// <summary>The only registration of its service.</summary>
    public const string Only = "Only";
    /// <summary>The last of several: a single resolve gets this one.</summary>
    public const string Wins = "Wins";
    /// <summary>Overridden by a later one, and still returned by IEnumerable&lt;T&gt;.</summary>
    public const string Enumerable = "Enumerable";
    /// <summary>A TryAdd that an earlier registration made a no-op.</summary>
    public const string Ignored = "Ignored";
    /// <summary>Taken out again by a later Replace or RemoveAll.</summary>
    public const string Removed = "Removed";
    /// <summary>A scanning call or a helper the finder cannot follow: what it registers is not known.</summary>
    public const string Unknown = "Unknown";
}

/// <summary>What the container gives a constructor parameter.</summary>
public static class DiRegistrationStatuses
{
    public const string Registered = "Registered", Supplied = "Supplied", Optional = "Optional", NotRegistered = "NotRegistered", CannotTell = "CannotTell";
}

public static class DiRegistrationUseKinds
{
    public const string Constructor = "Constructor", GetRequiredService = "GetRequiredService", GetService = "GetService", GetServices = "GetServices",
        Generic = "Generic", TypeOf = "TypeOf";
}

public static class DiRegistrationProblemKinds
{
    public const string NotRegistered = "NotRegistered", Captive = "Captive", Circular = "Circular", Duplicate = "Duplicate", Unused = "Unused";
    public static IReadOnlyList<string> All { get; } = [NotRegistered, Captive, Circular, Duplicate, Unused];
}
