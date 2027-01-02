namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Steps through window frames.
/// </summary>
public interface IEnumWindowFrames
{
    int Next(uint celt, IVsWindowFrame[] rgelt, out uint pceltFetched);

    int Skip(uint celt);

    int Reset();

    int Clone(out IEnumWindowFrames ppenum);
}
