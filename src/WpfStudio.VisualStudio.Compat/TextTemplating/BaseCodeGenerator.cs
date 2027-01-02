using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.TextTemplating.VSHost;

/// <summary>
/// A generator that only has to say what the other file contains.
/// </summary>
public abstract class BaseCodeGenerator : IVsSingleFileGenerator, IDisposable
{
    private IVsGeneratorProgress _progress;

    protected string FileNamespace { get; private set; } = "";

    protected string InputFilePath { get; private set; } = "";

    public abstract string GetDefaultExtension();

    int IVsSingleFileGenerator.DefaultExtension(out string pbstrDefaultExtension)
    {
        pbstrDefaultExtension = GetDefaultExtension();

        return VSConstants.S_OK;
    }

    int IVsSingleFileGenerator.Generate(
        string wszInputFilePath,
        string bstrInputFileContents,
        string wszDefaultNamespace,
        IntPtr[] rgbOutputFileContents,
        out uint pcbOutput,
        IVsGeneratorProgress pGenerateProgress)
    {
        ArgumentNullException.ThrowIfNull(bstrInputFileContents);

        InputFilePath = wszInputFilePath;
        FileNamespace = wszDefaultNamespace;
        _progress = pGenerateProgress;
        pcbOutput = 0;
        var made = GenerateCode(wszInputFilePath, bstrInputFileContents);
        if (made is null)
        {
            return VSConstants.E_FAIL;
        }

        // The caller frees this memory.
        rgbOutputFileContents[0] = Marshal.AllocCoTaskMem(made.Length);
        Marshal.Copy(made, 0, rgbOutputFileContents[0], made.Length);
        pcbOutput = (uint)made.Length;

        return VSConstants.S_OK;
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected abstract byte[] GenerateCode(string inputFileName, string inputFileContent);

    protected virtual void GeneratorErrorCallback(bool warning, uint level, string message, uint line, uint column)
    {
        _progress?.GeneratorError(warning ? 1 : 0, level, message, line, column);
    }

    protected virtual void Dispose(bool disposing)
    {
        _progress = null;
    }
}
