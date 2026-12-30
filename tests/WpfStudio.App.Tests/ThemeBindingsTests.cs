using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

/// <summary>
/// The theme shows an icon or a placeholder wherever a control is. The tree here declares no namespaces, as one that is made in code
/// does not, so a template that leaves its prefixes to the tree shows nothing. Every case has a thread of its own: WPF remembers there
/// what an earlier control of the same type has resolved.
/// </summary>
public sealed class ThemeBindingsTests
{
    [Theory]
    [InlineData(typeof(Button), null)]
    [InlineData(typeof(Button), "AccentButton")]
    [InlineData(typeof(Button), "IconButton")]
    [InlineData(typeof(ToggleButton), "ToolbarToggle")]
    [InlineData(typeof(RepeatButton), "SpinButton")]
    [InlineData(typeof(MenuItem), null)]
    public Task AControlShowsItsIcon(Type type, string? style) => WpfTest.RunAsync(() =>
    {
        var control = NewControl(type);
        Ui.SetIcon(control, "Copy");

        Show(control, style);

        Assert.Equal("Copy", FirstGlyph(control)?.Kind);
    });

    [Theory]
    [InlineData(typeof(TextBox))]
    [InlineData(typeof(NumberBox))]
    [InlineData(typeof(ComboBox))]
    public Task AnInputShowsItsPlaceholder(Type type) => WpfTest.RunAsync(() =>
    {
        var control = NewControl(type);
        Ui.SetPlaceholder(control, "Filter");

        Show(control, null);

        var hint = Assert.IsType<TextBlock>(control.Template.FindName("Hint", control));
        Assert.Equal("Filter", hint.Text);
    });

    private static Control NewControl(Type type) => Assert.IsAssignableFrom<Control>(Activator.CreateInstance(type));

    private static void Show(Control control, string? style)
    {
        var tree = new Border
        {
            Resources = WpfTest.Theme(),
            Child = control
        };
        if (style is not null)
        {
            control.Style = (Style)tree.FindResource(style);
        }

        tree.Measure(new Size(400, 100));
        tree.Arrange(new Rect(0, 0, 400, 100));
        WpfTest.Settle();
    }

    private static Glyph? FirstGlyph(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if ((child as Glyph ?? FirstGlyph(child)) is { } glyph)
            {
                return glyph;
            }
        }

        return null;
    }
}
