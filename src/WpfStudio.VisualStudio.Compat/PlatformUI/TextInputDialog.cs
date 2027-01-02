using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// Asks for a line of text.
/// </summary>
public class TextInputDialog : DialogWindow
{
    private const double Gap = 12;
    private const double LineWidth = 380;

    private readonly TextBox _input;
    private readonly Predicate<string> _validator;

    private TextInputDialog(string title, string prompt, int maxLength, string defaultText, Predicate<string> validator)
    {
        _validator = validator;
        Title = title;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        _input = new TextBox { Text = defaultText ?? string.Empty, MaxLength = maxLength, Width = LineWidth };
        _input.SetResourceReference(StyleProperty, VsResourceKeys.TextBoxStyleKey);

        var accept = NewButton("OK");
        accept.IsDefault = true;
        accept.Click += (_, _) => Accept();
        var cancel = NewButton("Cancel");
        cancel.IsCancel = true;

        Content = new StackPanel
        {
            Margin = new Thickness(Gap),
            Children =
            {
                new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, MaxWidth = LineWidth, Margin = new Thickness(0, 0, 0, Gap / 2) },
                _input,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, Gap, 0, 0),
                    Children = { accept, cancel }
                }
            }
        };
    }

    public static bool Show(string title, string prompt, string defaultText, out string text)
    {
        return Show(title, prompt, defaultText, null, out text);
    }

    public static bool Show(string title, string prompt, string defaultText, Predicate<string> validator, out string text)
    {
        return Show(title, prompt, 0, defaultText, validator, out text);
    }

    public static bool Show(string title, string prompt, int maxLength, string defaultText, Predicate<string> validator, out string text)
    {
        var dialog = new TextInputDialog(title, prompt, maxLength, defaultText, validator);
        var isAccepted = dialog.ShowModal() == true;
        text = isAccepted ? dialog._input.Text : null;

        return isAccepted;
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        Loaded += OnLoaded;
    }

    private static Button NewButton(string text)
    {
        var button = new Button { Content = text, MinWidth = 80, Margin = new Thickness(Gap / 2, 0, 0, 0) };
        button.SetResourceReference(StyleProperty, VsResourceKeys.ThemedDialogButtonStyleKey);

        return button;
    }

    // Extensions show a message for a text that won't do, so it is checked only once the user is done.
    private void Accept()
    {
        if (_validator is null || _validator(_input.Text))
        {
            DialogResult = true;
        }
        else
        {
            _input.Focus();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _input.Focus();
        _input.SelectAll();
    }
}
