namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// A setting is of another kind than the one that is asked for.
/// </summary>
public class IncompatibleSettingTypeException : Exception
{
    public IncompatibleSettingTypeException(string message)
        : base(message)
    {
    }
}
