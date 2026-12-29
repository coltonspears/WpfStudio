using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.App.Views.Shell;

public partial class StartPage : UserControl
{
    // Below this a column no longer holds an action with its shortcut.
    private const double TwoColumnWidth = 760;

    public StartPage()
    {
        InitializeComponent();
        SizeChanged += (_, args) => ArrangeColumns(args.NewSize.Width);
    }

    private void ArrangeColumns(double width)
    {
        var narrow = width < TwoColumnWidth;
        Page.Margin = narrow ? new Thickness(24, 28, 24, 24) : new Thickness(48, 40, 48, 32);
        Gap.Width = new GridLength(narrow ? 0 : 48);
        SecondColumn.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(SecondPart, narrow ? 0 : 2);
        Grid.SetRow(SecondPart, narrow ? 1 : 0);
        SecondPart.Margin = new Thickness(0, narrow ? 28 : 0, 0, 0);
    }
}
