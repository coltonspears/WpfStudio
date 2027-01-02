using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Makes another file from a file whenever it is saved.
/// </summary>
[Guid("3634494C-492F-4F91-8009-4541234E4E99")]
public interface IVsSingleFileGenerator
{
    int DefaultExtension(out string pbstrDefaultExtension);

    int Generate(string wszInputFilePath, string bstrInputFileContents, string wszDefaultNamespace, IntPtr[] rgbOutputFileContents, out uint pcbOutput, IVsGeneratorProgress pGenerateProgress);
}
