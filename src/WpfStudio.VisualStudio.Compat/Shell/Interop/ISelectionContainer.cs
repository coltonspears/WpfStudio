namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The objects whose properties show.
/// </summary>
public interface ISelectionContainer
{
    int CountObjects(uint dwFlags, out uint pc);

    int GetObjects(uint dwFlags, uint cObjects, object[] apUnkObjects);

    int SelectObjects(uint cSelect, object[] apUnkSelect, uint dwFlags);
}
