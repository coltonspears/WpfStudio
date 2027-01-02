namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// The ways to make a call.
/// </summary>
/// <param name="Signatures">The ways.</param>
/// <param name="ActiveSignature">The one that fits.</param>
/// <param name="ActiveParameter">The parameter at the place.</param>
internal sealed record SignatureAnswer(IReadOnlyList<SignatureEntry>? Signatures, int? ActiveSignature, int? ActiveParameter);
