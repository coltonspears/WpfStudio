namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The keys for a command.
/// </summary>
/// <param name="Key">The command.</param>
/// <param name="Editor">Where the keys work. <see cref="Everywhere"/> means the whole IDE.</param>
/// <param name="First">The keys to press.</param>
/// <param name="Second">The keys to press after that, or null when one press is enough.</param>
public sealed record CommandKeyBinding(CommandKey Key, Guid Editor, KeyStroke First, KeyStroke? Second)
{
    /// <summary>
    /// The scope for keys that work in the whole IDE.
    /// </summary>
    public static Guid Everywhere { get; } = new("5efc7975-14bc-11cf-9b2b-00aa00573819");
}
