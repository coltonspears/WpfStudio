namespace WpfStudio.Extensibility.Languages.Signatures;

/// <summary>
/// Knows the parameters of calls.
/// </summary>
public interface ISignatureHelper
{
    /// <summary>
    /// Whether the parameters show by themselves after a character.
    /// </summary>
    /// <param name="place">The place after the character.</param>
    /// <param name="typed">The character.</param>
    bool Begins(CodePlace place, char typed);

    /// <summary>
    /// Finds the ways to write the call around a place.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>Null when the place is in no call.</returns>
    Task<CallSignatures?> FindAsync(CodePlace place, CancellationToken cancellationToken = default);
}
