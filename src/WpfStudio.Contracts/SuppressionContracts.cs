namespace WpfStudio.Contracts;

/// <summary>Where a suppression is written: <c>#pragma warning</c> lines around the problem, or an attribute in the project's <c>GlobalSuppressions.cs</c>.</summary>
public enum SuppressionTarget { Source, SuppressionFile }

/// <summary>
/// Suppresses one C# problem. <paramref name="Start"/> and <paramref name="Length"/> are where it was reported; when they no longer fit the
/// file (a problem from a build has none), <paramref name="Line"/> and <paramref name="Column"/>, both from 1, say where it is.
/// </summary>
public sealed record SuppressDiagnosticRequest(string Path, long Version, string Id, int Start, int Length, int Line, int Column, SuppressionTarget Target);
