using System.Collections;
using System.Diagnostics;
using System.Windows.Controls;

namespace WpfStudio.InspectionFixture;

/// <summary>Holds the inspector's tree walk the way a busy machine does: the dispatcher thread waits without running.</summary>
internal sealed class TreeWalkFixture(PrimaryWindow primary)
{
    public void Apply(string command)
    {
        if (command != "tree-stall") return;
        var panel = new StallingPanel { Name = "StallingPanel" };
        panel.Children.Add(new TextBlock { Name = "StalledChild", Text = "Listed after the stall" });
        // First in the window, so that the rest of the window's content is walked after the stall.
        primary.PrimaryContent.Children.Insert(0, panel);
        primary.UpdateLayout();
    }
}

/// <summary>Sleeps for 600 ms whenever the inspection agent lists its logical children, as its tree walk does.</summary>
public sealed class StallingPanel : StackPanel
{
    protected override IEnumerator LogicalChildren
    {
        get
        {
            // WPF lists logical children as well, to raise Loaded for example. Only the agent's walk is held.
            if (new StackTrace().GetFrames().Any(frame => frame.GetMethod()?.DeclaringType?.Assembly.GetName().Name == "WpfStudio.Inspection.Agent"))
                Thread.Sleep(600);
            return base.LogicalChildren;
        }
    }
}
