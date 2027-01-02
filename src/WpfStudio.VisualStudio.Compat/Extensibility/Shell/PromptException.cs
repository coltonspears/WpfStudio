namespace Microsoft.VisualStudio.Extensibility.Shell;

/// <summary>
/// A question that makes no sense.
/// </summary>
/// <param name="message">Why.</param>
public class PromptException(string message) : Exception(message);
