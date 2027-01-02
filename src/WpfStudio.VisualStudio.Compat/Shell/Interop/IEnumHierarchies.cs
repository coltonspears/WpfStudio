namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Steps through hierarchies.
/// </summary>
public interface IEnumHierarchies
{
    int Next(uint celt, IVsHierarchy[] rgelt, out uint pceltFetched);

    int Skip(uint celt);

    int Reset();

    int Clone(out IEnumHierarchies ppenum);
}
