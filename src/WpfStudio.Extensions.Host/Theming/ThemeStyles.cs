using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using Microsoft.VisualStudio.Shell;

namespace WpfStudio.Extensions.Host.Theming;

/// <summary>
/// The fonts and the looks of controls under Visual Studio's names. Each look is WpfStudio's own for the kind of control, so that
/// extensions look like the rest of the window.
/// </summary>
/// <param name="application">The application, whose own styles are used.</param>
/// <param name="resources">Gets the resources.</param>
internal sealed class ThemeStyles(Application application, ResourceDictionary resources)
{
    // The sizes that Visual Studio names, in percent of the window's own.
    private static readonly int[] Sizes = [66, 90, 111, 122, 133, 155, 200, 283, 310, 330, 375];

    /// <summary>
    /// Adds them all.
    /// </summary>
    public void Add()
    {
        AddFonts();
        AddTexts();
        AddControls();
        AddLists();
        AddScrolling();
        AddProgressBar();

        // The application's own styles apply without a key, so there is nothing to put in.
        resources[VsResourceKeys.ThemedDialogDefaultStylesKey] = new ResourceDictionary();
    }

    private static double SizeOf(int percent) => SystemFonts.MessageFontSize * percent / 100;

    private static object? KeyOf(string name) => typeof(VsResourceKeys).GetProperty(name)?.GetValue(null);

    private void AddFonts()
    {
        resources[VsFonts.EnvironmentFontFamilyKey] = SystemFonts.MessageFontFamily;
        resources[VsFonts.EnvironmentFontSizeKey] = SystemFonts.MessageFontSize;
        resources[VsFonts.EnvironmentBoldFontWeightKey] = FontWeights.SemiBold;
        resources[VsFonts.CaptionFontFamilyKey] = SystemFonts.CaptionFontFamily;
        resources[VsFonts.CaptionFontSizeKey] = SystemFonts.CaptionFontSize;
        resources[VsFonts.CaptionFontWeightKey] = SystemFonts.CaptionFontWeight;
        foreach (var percent in Sizes)
        {
            resources[VsFonts.EnvironmentFontSizeKey.Replace("Environment", $"Environment{percent}Percent")] = SizeOf(percent);
            resources[VsFonts.EnvironmentFontSizeKey.Replace("EnvironmentFontSize", $"Environment{percent}PercentFontWeight")] = FontWeights.Normal;
        }
    }

    private void AddTexts()
    {
        foreach (var percent in Sizes)
        {
            AddStyle(typeof(TextBlock), new Setter(TextBlock.FontSizeProperty, SizeOf(percent)), KeyOf($"TextBlockEnvironment{percent}PercentFontSizeStyleKey"));
            AddStyle(typeof(Label), new Setter(Control.FontSizeProperty, SizeOf(percent)), KeyOf($"LabelEnvironment{percent}PercentFontSizeStyleKey"));
        }

        AddStyle(typeof(TextBlock), new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold), VsResourceKeys.TextBlockEnvironmentBoldStyleKey);
        AddStyle(typeof(Label), new Setter(Control.FontWeightProperty, FontWeights.SemiBold), VsResourceKeys.LabelEnvironmentBoldStyleKey);
        AddStyle(typeof(Label), VsResourceKeys.ThemedDialogLabelStyleKey);
        AddStyle(typeof(Hyperlink), VsResourceKeys.ThemedDialogHyperlinkStyleKey);
        AddStyle(typeof(ToolTip), VsResourceKeys.LargeToolTipStyleKey);
    }

    private void AddControls()
    {
        AddStyle(typeof(Button), VsResourceKeys.ButtonStyleKey, VsResourceKeys.ThemedDialogButtonStyleKey);
        AddStyle(typeof(ToggleButton), VsResourceKeys.ThemedDialogToggleButtonStyleKey);
        AddStyle(typeof(CheckBox), VsResourceKeys.CheckBoxStyleKey, VsResourceKeys.ThemedDialogCheckBoxStyleKey);
        AddStyle(typeof(RadioButton), VsResourceKeys.ThemedDialogRadioButtonStyleKey);
        AddStyle(typeof(ComboBox), VsResourceKeys.ComboBoxStyleKey, VsResourceKeys.ThemedDialogComboBoxStyleKey);
        AddStyle(typeof(ComboBoxItem), VsResourceKeys.ComboBoxItemStyleKey);
        AddStyle(typeof(TextBox), VsResourceKeys.TextBoxStyleKey, VsResourceKeys.ThemedDialogTextBoxStyleKey);
        AddStyle(typeof(ContextMenu), VsResourceKeys.ContextMenuStyleKey);
        AddStyle(typeof(GroupBox), VsResourceKeys.SectionHeaderGroupBoxStyleKey);
        AddStyle(typeof(TabControl), VsResourceKeys.ListDetailTabControlStyleKey, VsResourceKeys.ThemedDialogTabControlNavigationStyleKey);
        AddStyle(typeof(TabItem), VsResourceKeys.ThemedDialogTabItemNavigationStyleKey);
    }

    private void AddLists()
    {
        AddStyle(typeof(ListBox), VsResourceKeys.ThemedDialogListBoxStyleKey);
        AddStyle(typeof(ListView), VsResourceKeys.ThemedDialogListViewStyleKey);
        AddStyle(typeof(ListViewItem), VsResourceKeys.ThemedDialogListViewItemStyleKey, VsResourceKeys.ThemedDialogListViewItemGridStyleKey);
        AddStyle(typeof(GridViewColumnHeader), VsResourceKeys.ThemedDialogGridViewColumnHeaderStyleKey);
        AddStyle(typeof(Thumb), VsResourceKeys.ThemedDialogGridViewColumnHeaderGripperStyleKey);
        AddStyle(typeof(TreeView), VsResourceKeys.ThemedDialogTreeViewStyleKey);
        AddStyle(typeof(TreeViewItem), VsResourceKeys.ThemedDialogTreeViewItemStyleKey);
    }

    private void AddScrolling()
    {
        AddStyle(typeof(ScrollBar), VsResourceKeys.ScrollBarStyleKey, VsResourceKeys.UnthemedScrollBarStyleKey);
        AddStyle(typeof(ScrollViewer), VsResourceKeys.ScrollViewerStyleKey, VsResourceKeys.UnthemedScrollViewerStyleKey);
        AddStyle(typeof(ScrollViewer), VsResourceKeys.CustomGridViewScrollViewerStyleKey, VsResourceKeys.UnthemedGridViewScrollViewerStyleKey);
    }

    private void AddProgressBar()
    {
        AddStyle(typeof(ProgressBar), VsResourceKeys.ProgressBarStyleKey);

        // A control takes over the template of its style when it is set up.
        var bar = new ProgressBar();
        bar.BeginInit();
        bar.Style = (Style)resources[VsResourceKeys.ProgressBarStyleKey];
        bar.EndInit();
        resources[VsResourceKeys.ProgressBarTemplateKey] = bar.Template;
    }

    private void AddStyle(Type control, params object[] keys)
    {
        var style = new Style(control, application.TryFindResource(control) as Style);
        style.Seal();
        foreach (var key in keys)
        {
            resources[key] = style;
        }
    }

    private void AddStyle(Type control, Setter setter, object? key)
    {
        // Visual Studio has no look for labels at the smallest size.
        if (key is null)
        {
            return;
        }

        var style = new Style(control, application.TryFindResource(control) as Style);
        style.Setters.Add(setter);
        style.Seal();
        resources[key] = style;
    }
}
