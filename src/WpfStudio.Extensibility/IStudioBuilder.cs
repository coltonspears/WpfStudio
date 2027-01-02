using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensibility;

/// <summary>
/// Takes what an extension adds to WpfStudio. Everything it names is made with the extension's own services, so constructors can ask
/// for those and for everything WpfStudio offers: the interfaces below <c>WpfStudio.Extensibility.Ide</c> and <c>WpfStudio.Bridge</c>,
/// the <see cref="IContributionRegistry"/> and the messenger on which WpfStudio tells its news.
/// </summary>
public interface IStudioBuilder
{
    /// <summary>
    /// The extension's id.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// The extension's name.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The folder with the extension's files. They go when it is updated, so nothing of the user's belongs there.
    /// </summary>
    string Folder { get; }

    /// <summary>
    /// The extension's own services. Each is kept from other extensions and disposed when the window closes.
    /// </summary>
    IServiceCollection Services { get; }

    /// <summary>
    /// Adds a menu of its own.
    /// </summary>
    /// <param name="title">Its text.</param>
    /// <param name="place">The menu it goes into: one of <see cref="MenuPlaces"/>, or another menu that was added.</param>
    /// <returns>The place to put commands into it with.</returns>
    string AddMenu(string title, string place = MenuPlaces.Extensions);

    /// <summary>
    /// Adds a command.
    /// </summary>
    /// <typeparam name="TCommand">Does the work. It is made once.</typeparam>
    /// <param name="options">What it is called and where it goes.</param>
    void AddCommand<TCommand>(CommandOptions options)
        where TCommand : class, ICommandHandler;

    /// <summary>
    /// Adds a pane. The view gets the view model as its data context.
    /// </summary>
    /// <typeparam name="TView">The view: a WPF element.</typeparam>
    /// <typeparam name="TViewModel">The view model. It is made once, and everything else that asks for it gets the same one.</typeparam>
    /// <param name="options">What it is called and where it opens.</param>
    void AddPane<TView, TViewModel>(PaneOptions options)
        where TView : class
        where TViewModel : class;

    /// <summary>
    /// Adds settings that WpfStudio draws and keeps itself: one row for each public property that can be set, with its
    /// <see cref="System.ComponentModel.DisplayNameAttribute"/>, <see cref="System.ComponentModel.DescriptionAttribute"/> and
    /// <see cref="System.ComponentModel.CategoryAttribute"/>. Ask for <see cref="IOptions{TOptions}"/> to use them. The object there is
    /// always the same one, and a <see cref="SettingsSavedMessage{TSettings}"/> tells when the user has changed it.
    /// </summary>
    /// <typeparam name="TSettings">The settings, with their starting values.</typeparam>
    /// <param name="title">The page's name.</param>
    void AddSettings<TSettings>(string title)
        where TSettings : class, new();

    /// <summary>
    /// Adds a page of settings that the extension draws itself.
    /// </summary>
    /// <typeparam name="TPage">Makes the page and saves it.</typeparam>
    /// <param name="title">The page's name.</param>
    void AddOptionsPage<TPage>(string title)
        where TPage : class, IOptionsPageHandler;

    /// <summary>
    /// Adds a part that is made at once and connected by what it can do. It can be an <see cref="IStudioStart"/>, any of the helpers with
    /// code below <c>WpfStudio.Extensibility.Languages</c>, such as an <see cref="Languages.IHoverHelper"/>, an
    /// <see cref="Bridge.Code.ILineSuggester"/>, an <see cref="Explorer.IExplorerEntries"/>, or have methods with an
    /// <see cref="AgentToolAttribute"/>. One class can be several of them.
    /// </summary>
    /// <typeparam name="TPart">The part.</typeparam>
    void AddPart<TPart>()
        where TPart : class;
}
