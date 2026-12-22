using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.EditorConfig;

namespace WpfStudio.App.Features.Formatting;

/// <summary>
/// The status bar entry for the active document's indentation. Its dropdown chooses spaces (2, 4 or 8) or tabs for this
/// file without changing its lines, converts the file to one of them as one undo step, and opens the <c>.editorconfig</c>
/// that decided the indentation.
/// </summary>
public partial class IndentationIndicator : UserControl
{
    public IndentationIndicator() => InitializeComponent();

    // The menu is built when it opens, so it always describes the document that is active now.
    private void ShowChoices(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel { ActiveDocument: { } editor } shell) return;
        var menu = new ContextMenu { PlacementTarget = Indicator, Placement = PlacementMode.Top };
        var current = editor.Indentation;
        // Choosing without converting changes only what Tab and new lines insert in this file from now on.
        menu.Items.Add(new MenuItem { Header = "Indent new lines in this file with", IsEnabled = false });
        foreach (var choice in EditorViewModel.IndentationChoices)
        {
            var target = choice.UseSpaces ? choice : new EditorIndentation(current.Size, false, null);
            var item = new MenuItem
            {
                Header = choice.UseSpaces ? $"Spaces: {choice.Size}" : $"Tabs: {current.Size}",
                IsChecked = current.UseSpaces == target.UseSpaces && current.Size == target.Size,
                ToolTip = "Use this for the Tab key and new lines in this file while it is open. Existing lines are not changed.",
            };
            item.Click += (_, _) => editor.IndentationOverride = target;
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Convert this file's indentation to", IsEnabled = false });
        foreach (var choice in EditorViewModel.IndentationChoices)
        {
            var label = choice.UseSpaces ? $"Spaces, {choice.Size} per level" : $"Tabs, {current.Size} columns wide";
            var target = choice.UseSpaces ? choice : new EditorIndentation(current.Size, false, null);
            var item = new MenuItem
            {
                Header = label,
                IsEnabled = !editor.IsReadOnly,
                ToolTip = "Re-indent every line of this file, as one step that Undo reverses, and keep using this indentation for it.",
            };
            item.Click += (_, _) => editor.ConvertIndentationCommand.Execute(target);
            menu.Items.Add(item);
        }
        if (editor.Indentation.Source is { } source && File.Exists(source))
        {
            menu.Items.Add(new Separator());
            var open = new MenuItem { Header = "Open " + Path.GetFileName(Path.GetDirectoryName(source)) + "/.editorconfig" };
            open.Click += (_, _) => shell.OpenEditorConfigCommand.Execute(source);
            menu.Items.Add(open);
        }
        // Opened from the keyboard too, so the first choice takes focus.
        menu.Opened += (_, _) =>
        {
            if (menu.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsEnabled) is { } first) first.Focus();
        };
        menu.IsOpen = true;
    }
}
