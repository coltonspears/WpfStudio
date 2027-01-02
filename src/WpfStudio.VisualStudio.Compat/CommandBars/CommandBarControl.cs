namespace Microsoft.VisualStudio.CommandBars;

/// <summary>
/// An entry of a menu or toolbar.
/// </summary>
public interface CommandBarControl
{
    string Caption { get; set; }

    bool BeginGroup { get; set; }

    bool Enabled { get; set; }

    bool Visible { get; set; }

    string Tag { get; set; }

    string TooltipText { get; set; }

    int Index { get; }

    MsoControlType Type { get; }

    void Delete(object Temporary);

    void Execute();
}
