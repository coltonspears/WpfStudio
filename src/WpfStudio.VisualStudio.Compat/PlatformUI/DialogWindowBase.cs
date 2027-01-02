using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// A dialog that chooses the buttons of its title bar.
/// </summary>
public abstract class DialogWindowBase : Window
{
    public static readonly DependencyProperty HasMaximizeButtonProperty = Register(nameof(HasMaximizeButton), false);
    public static readonly DependencyProperty HasMinimizeButtonProperty = Register(nameof(HasMinimizeButton), false);
    public static readonly DependencyProperty HasDialogFrameProperty = Register(nameof(HasDialogFrame), true);
    public static readonly DependencyProperty HasHelpButtonProperty = Register(nameof(HasHelpButton), false);
    public static readonly DependencyProperty IsCloseButtonEnabledProperty = Register(nameof(IsCloseButtonEnabled), true);

    private const int StyleIndex = -16;
    private const int MaximizeBox = 0x10000;
    private const int MinimizeBox = 0x20000;

    public bool HasMaximizeButton
    {
        get => (bool)GetValue(HasMaximizeButtonProperty);
        set => SetValue(HasMaximizeButtonProperty, value);
    }

    public bool HasMinimizeButton
    {
        get => (bool)GetValue(HasMinimizeButtonProperty);
        set => SetValue(HasMinimizeButtonProperty, value);
    }

    public bool HasDialogFrame
    {
        get => (bool)GetValue(HasDialogFrameProperty);
        set => SetValue(HasDialogFrameProperty, value);
    }

    public bool HasHelpButton
    {
        get => (bool)GetValue(HasHelpButtonProperty);
        set => SetValue(HasHelpButtonProperty, value);
    }

    public bool IsCloseButtonEnabled
    {
        get => (bool)GetValue(IsCloseButtonEnabledProperty);
        set => SetValue(IsCloseButtonEnabledProperty, value);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ShowButtons();
    }

    protected virtual void InvokeDialogHelp()
    {
    }

    private static DependencyProperty Register(string name, bool isOn)
    {
        return DependencyProperty.Register(name, typeof(bool), typeof(DialogWindowBase), new PropertyMetadata(isOn, (window, _) => ((DialogWindowBase)window).ShowButtons()));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    private void ShowButtons()
    {
        var window = new WindowInteropHelper(this).Handle;
        if (window == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLong(window, StyleIndex) & ~(MaximizeBox | MinimizeBox);
        style |= HasMaximizeButton ? MaximizeBox : 0;
        style |= HasMinimizeButton ? MinimizeBox : 0;
        _ = SetWindowLong(window, StyleIndex, style);
    }
}
