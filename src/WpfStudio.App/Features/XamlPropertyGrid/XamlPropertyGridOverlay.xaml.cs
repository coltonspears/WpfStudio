using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfStudio.App.Features.XamlPropertyGrid;

public partial class XamlPropertyGridOverlay : UserControl
{
    public XamlPropertyGridOverlay() => InitializeComponent();

    /// <summary>Enter writes what was typed, as leaving the box does; the box keeps the focus for the next change.</summary>
    private void CommitOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box) return;
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        e.Handled = true;
    }

    /// <summary>A number box takes only what a number (or Auto, where the property reads it) can be made of; the value is checked again when written.</summary>
    private void NumberInput(object sender, TextCompositionEventArgs e)
    {
        var auto = sender is FrameworkElement { DataContext: XamlPropertyGridRowViewModel { AllowsAuto: true } };
        foreach (var c in e.Text)
            if (!(char.IsAsciiDigit(c) || c is '.' or '-' or '+' or 'e' or 'E' || auto && "AaUuTtOo".Contains(c, StringComparison.Ordinal)))
            {
                e.Handled = true;
                return;
            }
    }
}
