namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// No extension has described a setting of this name.
/// </summary>
public class SettingNotRegisteredException : Exception
{
    public SettingNotRegisteredException(string message)
        : base(message)
    {
    }
}
