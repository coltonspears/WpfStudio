using Microsoft.VisualStudio.Extensibility.Shell.Prompt;

namespace Microsoft.VisualStudio.Extensibility.Shell;

/// <summary>
/// The answers to a question.
/// </summary>
/// <typeparam name="TResult">What the answers stand for.</typeparam>
public record PromptOptions<TResult> : PromptOptions
    where TResult : struct
{
    public PromptOptions()
    {
    }

    public PromptOptions(ChoiceResultCollection<TResult> choices, int defaultChoiceIndex, TResult dismissedReturns)
    {
        Choices = choices;
        DefaultChoiceIndex = defaultChoiceIndex;
        DismissedReturns = dismissedReturns;
    }

    public ChoiceResultCollection<TResult> Choices { get; } = new();

    public int DefaultChoiceIndex { get; init; }

    public TResult DismissedReturns { get; init; }

    public PromptOptionsWithCancel<TResult> WithCancel(TResult cancelReturns, bool cancelIsDefault = false)
    {
        var choices = new ChoiceResultCollection<TResult>(Choices) { { "Cancel", cancelReturns } };

        return new PromptOptionsWithCancel<TResult>(choices, cancelIsDefault ? choices.Count - 1 : DefaultChoiceIndex, cancelReturns)
        {
            Icon = Icon,
            Title = Title
        };
    }
}
