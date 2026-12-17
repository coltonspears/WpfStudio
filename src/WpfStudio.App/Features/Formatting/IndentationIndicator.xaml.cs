using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.EditorConfig;

namespace WpfStudio.App.Features.Formatting;

/// <summary>
/// The status bar entry for the active document's indentation. Its dropdown converts the file to spaces (2, 4 or 8) or
/// tabs, as one undo step, and opens the <c>.editorconfig</c> that decided the indentation.
/// </summary>
public partial class IndentationIndicator : UserControl
{
    public IndentationIndicator() => InitializeComponent();

    // The menu is built when it opens, so it always describes the document that is active now.
    private void ShowChoices(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel { ActiveDocument: { } editor } shell) return;
        var menu = new ContextMenu { PlacementTarget = Indicator, Placement = PlacementMode.Top };
        menu.Items.Add(new MenuItem { Header = "Convert this file's indentation to", IsEnabled = false });
        var current = editor.Indentation;
        foreach (var choice in EditorViewModel.IndentationChoices)
        {
            var label = choice.UseSpaces ? $"Spaces, {choice.Size} per level" : $"Tabs, {current.Size} columns wide";
            var target = choice.UseSpaces ? choice : new EditorIndentation(current.Size, false, null);
            var item = new MenuItem
            {
                Header = label,
                IsChecked = current.UseSpaces == target.UseSpaces && (!target.UseSpaces || current.Size == target.Size),
                IsEnabled = !editor.IsReadOnly,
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
        menu.IsOpen = true;
    }
}
