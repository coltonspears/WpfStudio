using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The log of the IDE and its packages.
/// </summary>
public static class ActivityLog
{
    public static string LogFilePath => System.IO.Path.Combine(PackageFolders.Roaming, "ActivityLog.txt");

    public static void LogError(string source, string message)
    {
        Write(__ACTIVITYLOG_ENTRYTYPE.ALE_ERROR, source, message);
    }

    public static void LogWarning(string source, string message)
    {
        Write(__ACTIVITYLOG_ENTRYTYPE.ALE_WARNING, source, message);
    }

    public static void LogInformation(string source, string message)
    {
        Write(__ACTIVITYLOG_ENTRYTYPE.ALE_INFORMATION, source, message);
    }

    public static bool TryLogError(string source, string message)
    {
        LogError(source, message);
        return true;
    }

    public static bool TryLogWarning(string source, string message)
    {
        LogWarning(source, message);
        return true;
    }

    public static bool TryLogInformation(string source, string message)
    {
        LogInformation(source, message);
        return true;
    }

    private static void Write(__ACTIVITYLOG_ENTRYTYPE type, string source, string message)
    {
        (ServiceProvider.GlobalProvider.GetService(typeof(SVsActivityLog)) as IVsActivityLog)?.LogEntry((uint)type, source, message);
    }
}
