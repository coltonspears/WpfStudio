namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// A question to the user.
/// </summary>
internal sealed record Question(string Text, string Title, string Icon)
{
    public IReadOnlyList<string> Buttons { get; init; } = [];

    public int DefaultButton { get; init; }
}
