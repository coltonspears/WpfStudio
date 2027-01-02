namespace Microsoft.VisualStudio.Extensibility.Shell;

/// <summary>
/// A question for a text.
/// </summary>
public record InputPromptOptions : PromptOptions
{
    public static InputPromptOptions Default => new();

    public static InputPromptOptions Question => new() { Icon = ImageMoniker.KnownValues.StatusHelp };

    public string DefaultText { get; init; }
}
