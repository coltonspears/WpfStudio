using System.Globalization;
using System.IO;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The log that extensions write to. Errors also show in the Output pane.
/// </summary>
/// <param name="output">WpfStudio's Output pane.</param>
public sealed class ActivityLogService(IIdeOutput output) : IVsActivityLog
{
    private const string OutputName = "Extensions";

    private readonly Lock _gate = new();

    /// <inheritdoc/>
    public int LogEntry(uint actType, string pszSource, string pszDescription)
    {
        var kind = (__ACTIVITYLOG_ENTRYTYPE)actType switch
        {
            __ACTIVITYLOG_ENTRYTYPE.ALE_ERROR       => "Error",
            __ACTIVITYLOG_ENTRYTYPE.ALE_WARNING     => "Warning",
            _                                       => "Information"
        };
        var line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {kind} {pszSource}: {pszDescription}{Environment.NewLine}");
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ActivityLog.LogFilePath) ?? ".");
                File.AppendAllText(ActivityLog.LogFilePath, line);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A log that can't be written must not stop the extension that writes to it.
        }

        if (actType == (uint)__ACTIVITYLOG_ENTRYTYPE.ALE_ERROR)
        {
            output.Write(OutputName, line);
        }

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int LogEntryGuid(uint actType, string pszSource, string pszDescription, Guid guid) =>
        LogEntry(actType, pszSource, $"{pszDescription} {guid:B}");

    /// <inheritdoc/>
    public int LogEntryHr(uint actType, string pszSource, string pszDescription, int hr) =>
        LogEntry(actType, pszSource, $"{pszDescription} 0x{hr:X8}");

    /// <inheritdoc/>
    public int LogEntryGuidHr(uint actType, string pszSource, string pszDescription, Guid guid, int hr) =>
        LogEntry(actType, pszSource, $"{pszDescription} {guid:B} 0x{hr:X8}");

    /// <inheritdoc/>
    public int LogEntryPath(uint actType, string pszSource, string pszDescription, string pszPath) =>
        LogEntry(actType, pszSource, $"{pszDescription} {pszPath}");

    /// <inheritdoc/>
    public int LogEntryGuidPath(uint actType, string pszSource, string pszDescription, Guid guid, string pszPath) =>
        LogEntry(actType, pszSource, $"{pszDescription} {guid:B} {pszPath}");

    /// <inheritdoc/>
    public int LogEntryHrPath(uint actType, string pszSource, string pszDescription, int hr, string pszPath) =>
        LogEntry(actType, pszSource, $"{pszDescription} 0x{hr:X8} {pszPath}");

    /// <inheritdoc/>
    public int LogEntryGuidHrPath(uint actType, string pszSource, string pszDescription, Guid guid, int hr, string pszPath) =>
        LogEntry(actType, pszSource, $"{pszDescription} {guid:B} 0x{hr:X8} {pszPath}");
}
