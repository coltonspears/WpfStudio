namespace Microsoft.VisualStudio.CommandBars;

/// <summary>
/// A menu or toolbar.
/// </summary>
public interface CommandBar
{
    string Name { get; set; }

    bool Visible { get; set; }

    bool Enabled { get; set; }

    CommandBarControls Controls { get; }

    void Delete();
}
