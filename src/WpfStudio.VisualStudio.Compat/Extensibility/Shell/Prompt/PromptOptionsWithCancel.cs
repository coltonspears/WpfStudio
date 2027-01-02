namespace Microsoft.VisualStudio.Extensibility.Shell.Prompt;

/// <summary>
/// The answers to a question that can be cancelled.
/// </summary>
/// <typeparam name="TResult">What the answers stand for.</typeparam>
public record PromptOptionsWithCancel<TResult> : PromptOptions<TResult>
    where TResult : struct
{
    internal PromptOptionsWithCancel(ChoiceResultCollection<TResult> choices, int defaultChoiceIndex, TResult dismissedReturns)
        : base(choices, defaultChoiceIndex, dismissedReturns)
    {
    }
}
