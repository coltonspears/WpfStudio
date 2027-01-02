using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The debugger.
/// </summary>
[Guid("7D960B16-7AF8-11D0-8E5E-00A0C911005A")]
public interface IVsDebugger
{
    /// <summary>
    /// Asks to be told when the debugger starts, pauses or ends.
    /// </summary>
    /// <param name="pSink">Who is told.</param>
    /// <param name="pdwCookie">A number for <see cref="UnadviseDebuggerEvents"/>.</param>
    int AdviseDebuggerEvents(IVsDebuggerEvents pSink, out uint pdwCookie);

    /// <summary>
    /// Ends that.
    /// </summary>
    /// <param name="dwCookie">The number.</param>
    int UnadviseDebuggerEvents(uint dwCookie);

    /// <summary>
    /// What the debugger is doing.
    /// </summary>
    /// <param name="pdbgmode">A place for the answer.</param>
    int GetMode(DBGMODE[] pdbgmode);

    /// <summary>
    /// The value of an expression, as the debugger shows it above the code.
    /// </summary>
    /// <param name="pTextBuf">The file.</param>
    /// <param name="pTS">The place.</param>
    /// <param name="pszExpression">The expression.</param>
    /// <param name="pbstrValue">Its value.</param>
    [Support(ApiSupport.Partial, "Needs the expression. The place alone isn't enough.")]
    int GetDataTipValue(IVsTextLines pTextBuf, TextSpan[] pTS, string pszExpression, out string pbstrValue);

    /// <summary>
    /// Starts programs.
    /// </summary>
    /// <param name="cTargets">How many.</param>
    /// <param name="rgDebugTargetInfo">What to start.</param>
    [Support(ApiSupport.Unsupported, "Programs are started as the project says.")]
    int LaunchDebugTargets(uint cTargets, nint rgDebugTargetInfo);

    /// <summary>
    /// Whether a function has a breakpoint.
    /// </summary>
    /// <param name="guidLanguage">The language.</param>
    /// <param name="pszCodeLocationText">The function.</param>
    /// <param name="pfIsBreakpoint">The answer.</param>
    [Support(ApiSupport.Unsupported, "Breakpoints are only known by file and line.")]
    int IsBreakpointOnName(ref Guid guidLanguage, string pszCodeLocationText, out int pfIsBreakpoint);

    /// <summary>
    /// Whether code of a language can be edited while a program runs.
    /// </summary>
    /// <param name="guidLanguageService">The language.</param>
    [Support(ApiSupport.Unsupported, "Code can always be edited.")]
    int AllowEditsWhileDebugging(ref Guid guidLanguageService);
}
