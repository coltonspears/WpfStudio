using System.Windows.Controls;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Languages.Actions;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// Puts the changes that extensions offer into the menu of quick actions.
/// </summary>
internal static class OfferedActions
{
    /// <summary>
    /// Adds the changes, fixes first.
    /// </summary>
    /// <param name="menu">The menu.</param>
    /// <param name="actions">The changes.</param>
    /// <param name="file">The file they change.</param>
    public static void AddTo(ItemsControl menu, IReadOnlyList<CodeAction> actions, EditorViewModel file)
    {
        CodeActionKind? kind = null;
        foreach (var action in actions)
        {
            if (menu.Items.Count > 0 && kind != action.Kind)
            {
                menu.Items.Add(new Separator());
            }

            kind = action.Kind;
            menu.Items.Add(ItemOf(action, file));
        }
    }

    private static MenuItem ItemOf(CodeAction action, EditorViewModel file)
    {
        // A text block keeps underscores in titles from becoming access keys.
        var item = new MenuItem
        {
            Header = new TextBlock
            {
                Text = action.Title
            },
            ToolTip = action.Kind == CodeActionKind.Fix ? "Code fix" : "Refactoring"
        };
        if (action.Variants.Count == 0)
        {
            item.Click += (_, _) => action.RunAsync(CancellationToken.None).Forget(file.ReportFault);
        }

        foreach (var variant in action.Variants)
        {
            item.Items.Add(ItemOf(variant, file));
        }

        return item;
    }
}
