namespace WpfStudio.Mcp.Tools;

/// <summary>
/// The rule for the user's unsaved editor text: a tool writes it to disk only when the user turned on
/// <see cref="Setting"/>. Otherwise a tool that needs saved files refuses and names the documents, rather than saving them.
/// </summary>
public static class DocumentSaving
{
    /// <summary>The setting's name as the Agents (MCP) page shows it.</summary>
    public const string Setting = "Agents may save open documents";

    /// <summary>What the user turns on to let tools save, in a sentence for the model to pass on.</summary>
    public const string Hint = "The user can allow it with '" + Setting + "' under Settings > Agents (MCP).";

    /// <summary>Refuses <paramref name="action"/> when saving is not allowed and documents hold unsaved edits.</summary>
    /// <exception cref="InvalidOperationException">With a sentence that lists the unsaved documents and names the setting.</exception>
    public static void Require(bool allowed, string action, IReadOnlyList<string> unsaved)
    {
        if (!allowed && unsaved.Count > 0) throw new InvalidOperationException(Refusal(action, unsaved));
    }

    public static string Refusal(string action, IReadOnlyList<string> unsaved) =>
        $"{action} needs every document saved, and {unsaved.Count} {(unsaved.Count == 1 ? "document has" : "documents have")} unsaved edits in the editor: "
        + string.Join(", ", unsaved.Take(20)) + (unsaved.Count > 20 ? $" and {unsaved.Count - 20} more" : "")
        + $". Agents may not save the user's documents, and nothing was done. Ask the user to save or discard those edits. {Hint}";
}
