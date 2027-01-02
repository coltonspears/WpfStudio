namespace Microsoft.VisualStudio.CommandBars;

/// <summary>
/// A submenu.
/// </summary>
public interface CommandBarPopup : CommandBarControl
{
    new string Caption { get; set; }

    new bool BeginGroup { get; set; }

    new bool Enabled { get; set; }

    new bool Visible { get; set; }

    new string Tag { get; set; }

    new string TooltipText { get; set; }

    new int Index { get; }

    new MsoControlType Type { get; }

    new void Delete(object Temporary);

    new void Execute();

    CommandBar CommandBar { get; }

    CommandBarControls Controls { get; }
}
