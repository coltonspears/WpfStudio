using System.Globalization;
using System.Runtime.InteropServices;

namespace WpfStudio.Extensions.Host.Editing.Commands;

/// <summary>
/// A typed character in the form in which commands carry it.
/// </summary>
internal sealed class TypedCharacter : IDisposable
{
    // The size of a VARIANT in a 64-bit process.
    private const int Size = 24;

    /// <summary>
    /// Writes the character.
    /// </summary>
    /// <param name="character">The character.</param>
    public TypedCharacter(char character)
    {
        Address = Marshal.AllocCoTaskMem(Size);
        Marshal.GetNativeVariantForObject((ushort)character, Address);
    }

    /// <summary>
    /// Where it is.
    /// </summary>
    public nint Address { get; private set; }

    /// <summary>
    /// Reads the character that came with a command, or null when there is none.
    /// </summary>
    /// <param name="address">Where it is.</param>
    public static char? Read(nint address) => address == 0 ? null : Marshal.GetObjectForNativeVariant(address) switch
    {
        string { Length: > 0 } text => text[0],
        char character              => character,
        IConvertible number         => (char)number.ToUInt16(CultureInfo.InvariantCulture),
        _                           => null
    };

    /// <inheritdoc/>
    public void Dispose()
    {
        // A number has nothing in it that would have to be released on its own.
        Marshal.FreeCoTaskMem(Address);
        Address = 0;
    }
}
