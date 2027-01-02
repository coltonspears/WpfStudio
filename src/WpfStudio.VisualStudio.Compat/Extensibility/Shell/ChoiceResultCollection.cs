using System.Collections;

namespace Microsoft.VisualStudio.Extensibility.Shell;

/// <summary>
/// The answers to a question and what each stands for.
/// </summary>
/// <typeparam name="TResult">What the answers stand for.</typeparam>
public sealed class ChoiceResultCollection<TResult> : IReadOnlyList<KeyValuePair<ChoiceDescription, TResult>>, IEquatable<ChoiceResultCollection<TResult>>
    where TResult : struct
{
    private readonly List<KeyValuePair<ChoiceDescription, TResult>> _choices = [];

    public ChoiceResultCollection()
    {
    }

    public ChoiceResultCollection(IEnumerable<KeyValuePair<ChoiceDescription, TResult>> choices)
    {
        foreach (var (choice, result) in choices)
        {
            Add(choice, result);
        }
    }

    public int Count => _choices.Count;

    public KeyValuePair<ChoiceDescription, TResult> this[int index] => _choices[index];

    public void Add(ChoiceDescription choice, TResult result)
    {
        if (_choices.Any(item => item.Key == choice))
        {
            throw new PromptException($"There are two answers \"{choice.Text}\".");
        }

        _choices.Add(new KeyValuePair<ChoiceDescription, TResult>(choice, result));
    }

    public bool Equals(ChoiceResultCollection<TResult> other) => other is not null && _choices.SequenceEqual(other._choices);

    public override bool Equals(object obj) => obj is ChoiceResultCollection<TResult> other && Equals(other);

    public override int GetHashCode() => _choices.Count;

    public IEnumerator<KeyValuePair<ChoiceDescription, TResult>> GetEnumerator() => _choices.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
