namespace Microsoft.VisualStudio.Extensibility.Shell;

/// <summary>
/// An answer to a question.
/// </summary>
public readonly record struct ChoiceDescription
{
    public ChoiceDescription(string text)
    {
        Text = text;
    }

    public string Text { get; }

    public static implicit operator ChoiceDescription(string choiceText) => new(choiceText);

    public static ChoiceDescription FromString(string choiceText) => new(choiceText);
}
