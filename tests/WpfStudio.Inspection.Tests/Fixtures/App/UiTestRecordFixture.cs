using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace WpfStudio.InspectionFixture;

/// <summary>
/// A window to record UI test steps in, opened on request so that the other tests never see it. The window is off screen and the
/// pointer is never moved: input only goes through WPF's input staging, as <see cref="InputFixture"/> sends it, and the change a real
/// click or choice makes is then made directly, as the control would make it.
/// </summary>
internal sealed class UiTestRecordFixture
{
    private Window? _window;
    private Button? _save;
    private Button? _cancel;
    private TextBlock? _status;
    private ListBox? _themes;
    private CheckBox? _agree;

    public void Apply(string command)
    {
        if (!command.StartsWith("uitest-", StringComparison.Ordinal)) return;
        if (command == "uitest-open") Open();
        else if (_window is null) return;
        else if (command == "uitest-click-save") Click(_save!);
        else if (command == "uitest-click-cancel") Click(_cancel!);
        else if (command == "uitest-press-status")
        {
            // Down and up on a named element that is not a control: the recorder makes a click of it, unless picking takes the input.
            Send(_status!, Mouse.PreviewMouseDownEvent);
            Send(_status!, Mouse.PreviewMouseUpEvent);
        }
        else if (command == "uitest-choose-theme")
        {
            Send(_themes!, Mouse.PreviewMouseUpEvent);
            _themes!.SelectedIndex = 1;
        }
        else if (command == "uitest-agree")
        {
            Send(_agree!, Mouse.PreviewMouseUpEvent);
            _agree!.IsChecked = true;
        }
        else if (command == "uitest-close")
        {
            _window.Close();
            _window = null;
        }
    }

    private void Open()
    {
        if (_window is not null) return;
        _save = new Button { Name = "RecorderSave", Content = "Save" };
        _cancel = new Button { Content = "Cancel" };
        _status = new TextBlock { Name = "RecorderStatus", Text = "Ready" };
        _themes = new ListBox { Name = "RecorderThemes", Height = 80 };
        _themes.Items.Add("Light");
        _themes.Items.Add("Dark");
        _themes.Items.Add("High contrast");
        _agree = new CheckBox { Name = "RecorderAgree", Content = "I agree" };
        // An AutomationId is preferred to the x:Name.
        AutomationProperties.SetAutomationId(_agree, "AgreeCheck");
        var content = new StackPanel();
        foreach (var element in new UIElement[] { _save, _cancel, _status, _themes, _agree }) content.Children.Add(element);
        _window = new Window
        {
            Name = "UiTestRecordWindow", Title = "Recorder fixture", Left = -32000, Top = -32000, Width = 300, Height = 320,
            ShowActivated = false, ShowInTaskbar = false, Content = content
        };
        _window.Show();
    }

    /// <summary>The pointer's release on the button, then the click a button raises for it.</summary>
    private static void Click(Button button)
    {
        Send(button, Mouse.PreviewMouseUpEvent);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static void Send(UIElement target, RoutedEvent routedEvent) =>
        InputManager.Current.ProcessInput(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        { RoutedEvent = routedEvent, Source = target });
}
