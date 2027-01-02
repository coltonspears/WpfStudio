using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor.Help;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests.Languages;

/// <summary>
/// What extensions are told about declarations, and how their answers look.
/// </summary>
public sealed class OfferedLensTests
{
    [Fact]
    public void DeclarationsAreDescribed()
    {
        const string source = """
            [Obsolete] public sealed record Shape
            {
                private int _sides;
                public Shape() { }
                public event EventHandler? Changed;
                public int Sides { get; }
                public int Twice => 2;
                public T Get<T>() => default;
                enum Color { Red }
            }
            interface IShape { }
            """;

        var found = CodeElements.Find(source,
        [
            Entry(source, "Shape", 1, 10), Entry(source, "_sides", 3, 3), Entry(source, "Shape", 4, 4), Entry(source, "Changed", 5, 5), Entry(source, "Sides", 6, 6),
            Entry(source, "Twice", 7, 7), Entry(source, "Get", 8, 8), Entry(source, "Color", 9, 9), Entry(source, "IShape", 11, 11)
        ]);

        Assert.Equal(
            [
                "Shape Class", "Shape._sides Field", "Shape.Shape Constructor", "Shape.Changed Event", "Shape.Sides Property", "Shape.Twice Property", "Shape.Get Method",
                "Shape.Color Enum", "IShape Interface"
            ],
            found.Select(element => $"{element.Description} {element.Kind}"));
        Assert.StartsWith("[Obsolete]", source[found[0].Start..], StringComparison.Ordinal);
        Assert.Equal("}", source.Substring(found[0].Start, found[0].Length).TrimEnd()[^1..]);
    }

    [Fact]
    public void ColumnsShareTheRoom()
    {
        var details = new LensDetails([new("A", 100), new("B", 0.5), new("C", 0)], [new(["1", "2", "3"], null)]);

        var card = LensDetailsCard.Create("X", details, () => { });

        Assert.Equal([100, 190, 190], card.Rows[0].Cells.Select(cell => cell.Width));
        Assert.True(card.HasTitles);
        Assert.False(card.Rows[0].OpenCommand.CanExecute(null));
    }

    [Fact]
    public Task TheCardShowsTheTable() => OnDispatcherAsync(async () =>
    {
        var opened = 0;
        var closed = 0;
        var details = new LensDetails([new("Name", 1)], [new(["Ada"], () => opened++)])
        {
            Drawings = ["drawn"],
            Commands = [new("All", () => opened++)]
        };
        var view = new LensDetailsView
        {
            DataContext = LensDetailsCard.Create("Thing.Run", details, () => closed++)
        };
        var window = new Window { Content = view, Left = -3000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        var texts = PartsOf<TextBlock>(view).Select(text => text.Text).ToList();
        Assert.Equal(["Thing.Run", "Name", "Ada", "drawn"], texts.Intersect(["Thing.Run", "Name", "Ada", "drawn"]));
        var row = PartsOf<Button>(view).First(button => button.DataContext is LensRow);
        row.Command.Execute(null);
        Assert.Equal((1, 1), (opened, closed));
        window.Close();
    });

    [Fact]
    public Task TheRowFollowsTheExtension() => OnDispatcherAsync(async () =>
    {
        const string source = "class Thing\n{\n    void Run() { }\n}\n";
        var messenger = new WeakReferenceMessenger();
        var language = new ScriptedLanguage
        {
            Say = element => element.Kind == CodeElementKind.Method ? "used at night" : null
        };
        var help = new CodeHelp(new Lazy<CodeHelpers>(language.Alone), messenger);
        help.Begin();
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Thing.cs"), source);
        using var file = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { })
        {
            Preferences = new EditorPreferences(new FontCatalog()),
            CodeHelp = help
        };
        var editor = new EditorSurface { ViewModel = file };
        var window = new Window { Content = editor, Width = 600, Height = 400, Left = -3000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        file.ShowCounts(new CodeLensResult(state.Version, [Entry(source, "Thing", 1, 4), Entry(source, "Run", 3, 3)], Complete: true));
        Assert.Equal(["0 references", "0 references", "used at night"], TextsOf(editor));

        language.Say = element => element.Kind == CodeElementKind.Class ? "used by day" : null;
        messenger.Send(new LensesChangedMessage(state.Path));
        Assert.Equal(["0 references", "used by day", "0 references"], TextsOf(editor));

        file.ShowCodeLens = false;
        Assert.DoesNotContain("used by day", TextsOf(editor));
        window.Close();
    });

    private static IEnumerable<string> TextsOf(EditorSurface editor)
    {
        editor.UpdateLayout();
        editor.TextArea.TextView.EnsureVisualLines();

        return [.. PartsOf<TextBlock>(editor.TextArea.TextView).Select(text => text.Text).Where(text => !text.Contains('|'))];
    }

    private static CodeLensEntry Entry(string source, string name, int line, int last)
    {
        var start = source
            .Split('\n')
            .Take(line - 1)
            .Sum(text => text.Length + 1);

        return new CodeLensEntry(line, source.IndexOf(name, start, StringComparison.Ordinal), name, 0, 0, StartLine: line, EndLine: last);
    }

    private static IEnumerable<T> PartsOf<T>(DependencyObject owner)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(owner); index++)
        {
            var child = VisualTreeHelper.GetChild(owner, index);
            if (child is T part)
            {
                yield return part;
            }

            foreach (var inner in PartsOf<T>(child))
            {
                yield return inner;
            }
        }
    }
}
