namespace WpfStudio.Extensibility;

/// <summary>
/// An extension made for WpfStudio. Its package names the library with this class as an asset of the type
/// <c>WpfStudio.Extension</c>.
/// </summary>
/// <example>
/// <code>
/// public sealed class TodoExtension : IStudioExtension
/// {
///     public void Configure(IStudioBuilder studio)
///     {
///         studio.Services.AddSingleton&lt;ITodoList, TodoList&gt;();
///         studio.AddPane&lt;TodoView, TodoViewModel&gt;(new PaneOptions("To do"));
///         studio.AddCommand&lt;AddTodoCommand&gt;(new CommandOptions("Add a to do") { Places = [MenuPlaces.EditorContext] });
///     }
/// }
/// </code>
/// </example>
public interface IStudioExtension
{
    /// <summary>
    /// Says what the extension adds. Runs once on the UI thread, soon after the window is there. Nothing is made yet: each part is made
    /// when it is needed for the first time.
    /// </summary>
    /// <param name="studio">Takes what the extension adds.</param>
    void Configure(IStudioBuilder studio);
}
