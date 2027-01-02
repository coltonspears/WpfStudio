namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Steps through the cookies of open documents.
/// </summary>
public interface IEnumRunningDocuments
{
    int Next(uint celt, uint[] rgelt, out uint pceltFetched);

    int Skip(uint celt);

    int Reset();

    int Clone(out IEnumRunningDocuments ppenum);
}
