using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Takes what a generator tells while it works.
/// </summary>
[Guid("BED89B98-6EC9-43CB-B0A8-41D6E2D6669D")]
public interface IVsGeneratorProgress
{
    int GeneratorError(int fWarning, uint dwLevel, string bstrError, uint dwLine, uint dwColumn);

    int Progress(uint nComplete, uint nTotal);
}
