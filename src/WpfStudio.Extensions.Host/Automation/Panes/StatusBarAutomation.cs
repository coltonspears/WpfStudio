using EnvDTE;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The status bar in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class StatusBarAutomation(IAutomation automation) : AutomationObject(automation)
{
    private IIdeProgress? _progress;

    public DTE Parent => DTE;

    public string Text
    {
        get => Automation.Ide.Status.Text;
        set => Automation.Ide.Status.Text = value;
    }

    public void Clear() => Text = "";

    public void Animate(bool On, object AnimationType)
    {
        // The status bar of WpfStudio has no pictures that move.
    }

    public void Highlight(bool Highlight)
    {
        // Nor one color for each message.
    }

    public void SetLineColumnCharacter(int Line, int Column, int Character)
    {
        // The line and column are always those of the caret.
    }

    public void Progress(bool InProgress, string Label = "", int AmountCompleted = 0, int Total = 0)
    {
        if (!InProgress)
        {
            _progress?.Dispose();
            _progress = null;

            return;
        }

        _progress ??= Automation.Ide.Status.Begin(Label);
        _progress.Report(Label, Total > 0 ? (double)AmountCompleted / Total : null);
    }
}
