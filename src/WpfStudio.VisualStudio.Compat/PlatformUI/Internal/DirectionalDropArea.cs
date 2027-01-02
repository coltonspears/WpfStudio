namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// Where on an item something is dropped.
/// </summary>
[Flags]
public enum DirectionalDropArea
{
    None = 0,
    On = 1,
    Above = 2,
    Below = 4
}
