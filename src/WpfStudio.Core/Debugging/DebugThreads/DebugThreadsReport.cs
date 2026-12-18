using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Debugging.DebugThreads;

/// <summary>Every thread and its stack as plain text, for an issue or a chat: a header line per thread and its frames indented below, as .NET prints a stack trace.</summary>
public static class DebugThreadsReport
{
    public static string Write(IReadOnlyList<DebugThreadsInfo> threads, int currentThreadId, int totalThreads, string summary)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{Count(threads.Count)}").Append(totalThreads > threads.Count ? $" of {totalThreads.ToString(CultureInfo.InvariantCulture)}" : "").AppendLine();
        if (summary.Length > 0) text.AppendLine(summary);
        foreach (var thread in threads)
        {
            text.AppendLine();
            text.Append(CultureInfo.InvariantCulture, $"Thread {thread.Id}");
            if (DebugThreadsKinds.HasMeaningfulName(thread.Thread.Name)) text.Append(" \"").Append(thread.Thread.Name.Trim()).Append('"');
            text.Append(" · ").Append(thread.KindText).Append(" · ").Append(thread.Hint.Text);
            if (thread.DecidingFrame is { } deciding) text.Append(" (").Append(deciding.ShortName).Append(')');
            if (thread.Id == currentThreadId) text.Append(" · current");
            text.AppendLine();
            if (thread.Thread.Error is { } error) text.Append("    Stack not read: ").AppendLine(error);
            foreach (var frame in thread.Thread.Frames)
            {
                text.Append("    at ").Append(frame.Name);
                if (frame.HasSource) text.Append(" in ").Append(frame.Path).Append(":line ").Append(frame.Line.ToString(CultureInfo.InvariantCulture));
                text.AppendLine();
            }
            if (thread.Thread.IsTruncated) text.AppendLine("    … deeper frames were not read");
        }
        return text.ToString();
    }

    private static string Count(int count) => count == 1 ? "1 thread" : $"{count.ToString(CultureInfo.InvariantCulture)} threads";
}
