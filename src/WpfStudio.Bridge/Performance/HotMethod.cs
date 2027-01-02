namespace WpfStudio.Bridge.Performance;

/// <summary>
/// A method in a performance recording.
/// </summary>
/// <param name="Method">Its name with its class.</param>
/// <param name="Module">The library it is in.</param>
/// <param name="SelfShare">The share of the time it took itself, from 0 to 1.</param>
/// <param name="TotalShare">The share of the time together with what it called.</param>
/// <param name="IsOwnCode">Whether it belongs to the user's code.</param>
public sealed record HotMethod(string Method, string Module, double SelfShare, double TotalShare, bool IsOwnCode);
