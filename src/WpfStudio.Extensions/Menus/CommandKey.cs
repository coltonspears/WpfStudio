namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The name of a command, menu, group or icon: a GUID for the set and a number in it.
/// </summary>
/// <param name="Set">The set.</param>
/// <param name="Id">The number in the set.</param>
public readonly record struct CommandKey(Guid Set, int Id)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Set:D}:{Id}";

    /// <summary>
    /// Reads what <see cref="ToString"/> wrote.
    /// </summary>
    public static CommandKey? Parse(string text)
    {
        var colon = text.LastIndexOf(':');

        return colon > 0 && Guid.TryParse(text[..colon], out var set) && int.TryParse(text[(colon + 1)..], out var id) ? new CommandKey(set, id) : null;
    }
}
