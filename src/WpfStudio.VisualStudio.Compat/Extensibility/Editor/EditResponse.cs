namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Whether changes could be made.
/// </summary>
public sealed class EditResponse
{
    internal EditResponse(bool succeeded, string message)
    {
        Succeeded = succeeded;
        Message = message;
    }

    public bool Succeeded { get; }

    public string Message { get; }
}
