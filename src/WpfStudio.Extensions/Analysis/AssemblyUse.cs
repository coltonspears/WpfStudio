namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// What one assembly of a package uses.
/// </summary>
/// <param name="Name">The assembly's name.</param>
/// <param name="Framework">The framework it was built for, such as <c>.NETFramework,Version=v4.8</c>. Empty when it doesn't say.</param>
/// <param name="References">The names of the assemblies it refers to.</param>
/// <param name="Uses">What it uses from them.</param>
public sealed record AssemblyUse(string Name, string Framework, IReadOnlyList<string> References, IReadOnlyList<ApiUse> Uses)
{
    /// <summary>
    /// Where it is in the package.
    /// </summary>
    public string Path { get; init; } = "";
}
