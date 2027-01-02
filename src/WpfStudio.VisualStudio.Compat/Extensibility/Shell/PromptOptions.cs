using Microsoft.VisualStudio.Extensibility.Shell.Prompt;

namespace Microsoft.VisualStudio.Extensibility.Shell;

/// <summary>
/// What a question looks like.
/// </summary>
public abstract record PromptOptions
{
    public static PromptOptions<bool> OK => new() { Choices = { { "OK", true } } };

    public static PromptOptionsWithCancel<bool> OKCancel => OK.WithCancel(false);

    public static PromptOptionsWithCancel<bool> RetryCancel => new PromptOptions<bool> { Choices = { { "Retry", true } } }.WithCancel(false);

    public static PromptOptions<bool> AlertConfirm => OK with { Icon = ImageMoniker.KnownValues.StatusWarning };

    public static PromptOptions<bool> WarningConfirm => OK with { Icon = ImageMoniker.KnownValues.StatusWarning };

    public static PromptOptions<bool> ErrorConfirm => OK with { Icon = ImageMoniker.KnownValues.StatusError };

    public static PromptOptions<bool> HelpConfirm => OK with { Icon = ImageMoniker.KnownValues.StatusHelp };

    public static PromptOptions<bool> InformationConfirm => OK with { Icon = ImageMoniker.KnownValues.StatusInformation };

    public ImageMoniker? Icon { get; init; }

    public string Title { get; init; }
}
