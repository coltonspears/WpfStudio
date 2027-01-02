using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Extensibility.Languages.Lenses;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// What an extension tells about a declaration after a click.
/// </summary>
/// <param name="Title">The declaration.</param>
/// <param name="Columns">The titles of the columns.</param>
/// <param name="Rows">The rows of the table.</param>
/// <param name="Drawings">What the extension has drawn itself.</param>
/// <param name="Commands">The commands below.</param>
/// <param name="CloseCommand">Closes the card.</param>
public sealed record LensDetailsCard(
    string Title,
    IReadOnlyList<LensCell> Columns,
    IReadOnlyList<LensRow> Rows,
    IReadOnlyList<object> Drawings,
    IReadOnlyList<LensLink> Commands,
    ICommand CloseCommand)
{
    /// <summary>
    /// The room for the table.
    /// </summary>
    public const double TableWidth = 480;

    private const double SmallestColumn = 40;

    /// <summary>
    /// Whether the columns have titles.
    /// </summary>
    public bool HasTitles => Rows.Count > 0 && Columns.Any(column => column.Text.Length > 0);

    /// <summary>
    /// Creates it.
    /// </summary>
    /// <param name="title">The declaration.</param>
    /// <param name="details">What the extension tells.</param>
    /// <param name="close">Closes the card.</param>
    public static LensDetailsCard Create(string title, LensDetails details, Action close)
    {
        var widths = WidthsOf(details.Columns);

        return new LensDetailsCard(
            title,
            [.. details.Columns.Select((column, index) => new LensCell(column.Title, widths[index]))],
            [.. details.Entries.Select(entry => new LensRow([.. entry.Fields.Select((field, index) => new LensCell(field, widths[index]))], entry.ToolTip, CommandOf(entry.Open, close)))],
            details.Drawings,
            [.. details.Commands.Select(command => new LensLink(command.Title, CommandOf(command.Run, close)))],
            new RelayCommand(close));
    }

    private static IReadOnlyList<double> WidthsOf(IReadOnlyList<LensColumn> columns)
    {
        var free = Math.Max(0, TableWidth - columns.Where(column => column.Width > 1).Sum(column => column.Width));
        var equal = free / Math.Max(1, columns.Count(column => column.Width <= 1));

        return
        [
            .. columns.Select(column => Math.Max(SmallestColumn, column.Width switch
            {
                > 1 => column.Width,
                > 0 => column.Width * free,
                _   => equal
            }))
        ];
    }

    private static RelayCommand CommandOf(Action? action, Action close) => new(
        () =>
        {
            close();
            action?.Invoke();
        },
        () => action is not null);
}
