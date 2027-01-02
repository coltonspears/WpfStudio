using Microsoft.Extensions.DependencyInjection;
using WpfStudio.Extensibility;
using WpfStudio.Extensibility.Contributions;

namespace TodoExtension;

/// <summary>
/// Says what the extension adds to WpfStudio.
/// </summary>
public sealed class TodoExtension : IStudioExtension
{
    /// <inheritdoc/>
    public void Configure(IStudioBuilder studio)
    {
        studio.Services.AddSingleton<ITodoFinder, TodoFinder>();
        studio.AddSettings<TodoSettings>("To-do comments");
        studio.AddPane<TodoView, TodoViewModel>(new PaneOptions("To-do comments") { Icon = "Check", Shortcut = "Ctrl+Alt+Shift+T" });

        var menu = studio.AddMenu("To-do comments");
        studio.AddCommand<AddTodoCommand>(new CommandOptions("Add a to-do comment")
        {
            Detail = "Writes a comment above the line with the caret",
            Places = [menu, MenuPlaces.EditorContext]
        });
        studio.AddCommand<MeasureViewCommand>(new CommandOptions("Measure this view")
        {
            Detail = "Draws the XAML file and says how large it is",
            Places = [menu]
        });

        studio.AddPart<TodoHover>();
        studio.AddPart<TodoTools>();
    }
}
