using WpfStudio.Contracts;

namespace WpfStudio.App.Controls;

public sealed partial class EditorSurface
{
    /// <summary>The light bulb's click: the same menu as Ctrl+., at the caret.</summary>
    internal void ShowQuickActionsFromLightBulb()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        Focus();
        ShowQuickActionsAsync(vm).Forget(vm.ReportFault);
    }
}
