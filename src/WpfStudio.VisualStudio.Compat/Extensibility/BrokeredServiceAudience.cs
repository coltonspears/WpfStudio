namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Who may use a service.
/// </summary>
[Flags]
public enum BrokeredServiceAudience
{
    Local = 3,
    Public = 268435456
}
