using WpfStudio.Contracts;
using WpfStudio.Extensibility.Languages.Signatures;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// Brings an extension's ways to write a call into the form that the editor's card shows.
/// </summary>
internal static class OfferedSignatures
{
    /// <summary>
    /// The card's form.
    /// </summary>
    /// <param name="call">The ways to write the call.</param>
    /// <param name="version">The version of the text.</param>
    /// <param name="start">Where the card stands.</param>
    public static SignatureHelpResult ResultOf(CallSignatures call, long version, int start) => new(
        version,
        call.Parameter,
        [.. call.Signatures.Select(EntryOf)],
        call.Signature,
        start);

    private static SignatureEntry EntryOf(CallSignature signature)
    {
        var parameters = signature.Parameters
            .Select(parameter => new SignatureParameter(parameter.Text, "", parameter.Description, parameter.Text))
            .ToList();
        var first = signature.Parameters.Count > 0 ? signature.Text.IndexOf(signature.Parameters[0].Text, StringComparison.Ordinal) : -1;
        var last = signature.Parameters.Count > 0 ? signature.Text.LastIndexOf(signature.Parameters.Last().Text, StringComparison.Ordinal) : -1;

        // The brackets are a part of what stands before and after the parameters: not every language writes round ones.
        return first < 0 || last < first
            ? new SignatureEntry(signature.Text, signature.Description, [], signature.Text, "")
            : new SignatureEntry(
                signature.Text,
                signature.Description,
                parameters,
                signature.Text[..first],
                signature.Text[(last + signature.Parameters.Last().Text.Length)..]);
    }
}
