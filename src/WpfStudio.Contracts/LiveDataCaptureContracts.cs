using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Contracts;

/// <summary>
/// Data captured from a running application, to be written as a view's design data. <paramref name="ProjectAssembly"/> is the
/// view's project assembly, whose types the file names without an assembly as the project's own markup does.
/// <paramref name="Excluded"/> are the paths the review unticked (<c>Customer.Address</c>, <c>Orders[3]</c>); each is left
/// out with everything beneath it.
/// </summary>
public sealed record LiveDataWriteRequest(LiveDataValue Root, string? ProjectAssembly, IReadOnlySet<string> Excluded);

/// <summary>
/// A design data file made from captured data. <paramref name="Creatable"/> says the designer can build it as XAML builds
/// any object, with constructors and setters; otherwise the file is marked to be read without constructors, and
/// <paramref name="Notes"/> say why, along with anything left out. <paramref name="Error"/> says why no file could be made.
/// </summary>
public sealed record LiveDataWriteResult(string? Text, bool Creatable, IReadOnlyList<string> Notes, string? Error = null, string? RootType = null)
{
    public bool Success => Text is not null;
}
