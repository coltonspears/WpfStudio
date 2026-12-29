namespace WpfStudio.Core.Debugging.DebugInline;

/// <summary>An expression kept on a line: its value shows there whenever the debugger stops in the member around the line.</summary>
public sealed record PinnedExpression(string Path, int Line, string Expression)
{
    /// <summary>What <see cref="DebugInlineHistory"/> knows the value by; no variable's key starts like this.</summary>
    public static string KeyOf(string expression) => "pin:" + expression;
}
