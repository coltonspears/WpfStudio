namespace WpfStudio.Extensibility.Languages.Signatures;

/// <summary>
/// The ways to write a call.
/// </summary>
/// <param name="Signatures">Each way.</param>
/// <param name="Signature">The one that fits what is typed best.</param>
/// <param name="Parameter">The parameter that is being typed.</param>
public sealed record CallSignatures(IReadOnlyList<CallSignature> Signatures, int Signature, int Parameter);
