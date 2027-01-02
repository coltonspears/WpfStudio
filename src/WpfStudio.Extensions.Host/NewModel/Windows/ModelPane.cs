using System.ComponentModel;
using System.Windows;
using Microsoft.VisualStudio.Extensibility.ToolWindows;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Host.NewModel.Commands;
using WpfStudio.Extensions.Translation;
using Task = System.Threading.Tasks.Task;
using ToolWindow = Microsoft.VisualStudio.Extensibility.ToolWindows.ToolWindow;

namespace WpfStudio.Extensions.Host.NewModel.Windows;

/// <summary>
/// A tool window of an extension of the newer model.
/// </summary>
internal sealed class ModelPane : IPaneHandler
{
    private readonly ModelTexts _texts;
    private readonly ModelParts _parts;
    private readonly SerialWork _work;
    private Task? _preparing;

    /// <summary>
    /// Takes the window of an extension.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="texts">The extension's texts.</param>
    /// <param name="parts">What the window needs.</param>
    /// <param name="work">Calls the extension.</param>
    public ModelPane(ToolWindow window, ModelTexts texts, ModelParts parts, SerialWork work)
    {
        _texts = texts;
        _parts = parts;
        _work = work;
        Window = window;
        Configuration = window.ToolWindowConfiguration;
        Id = PaneIds.Of(window.GetType().GUID);
    }

    /// <summary>
    /// The extension's object.
    /// </summary>
    public ToolWindow Window { get; }

    /// <summary>
    /// What the extension says about it.
    /// </summary>
    public ToolWindowConfiguration Configuration { get; }

    /// <summary>
    /// Its id in WpfStudio's window.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// What WpfStudio's window has to know of it.
    /// </summary>
    /// <param name="owner">The name of the extension.</param>
    public ContributedPane Describe(string owner) => new(Id, TitleOr(owner), owner, SideOf(Configuration), this);

    /// <summary>
    /// Begins to show it whenever the extension wants it to be there.
    /// </summary>
    public void Begin()
    {
        if (Configuration.VisibleWhen is not { } condition)
        {
            return;
        }

        _parts.Conditions.Follow(condition, ShowOrHide);
        if (_parts.Conditions.IsMet(condition))
        {
            ShowOrHide(isWanted: true);
        }
    }

    /// <inheritdoc/>
    public async Task<object> CreateAsync(ContributedPane pane, CancellationToken cancellationToken = default)
    {
        await (_preparing ??= Task.Run(() => Window.InitializeAsync(CancellationToken.None), CancellationToken.None));
        var control = await Task.Run(() => Window.GetContentAsync(cancellationToken), cancellationToken);
        var view = await RemoteView.MakeAsync(control, cancellationToken);
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        _parts.Panes.SetTitle(Id, TitleOr(pane.Title));
        Window.PropertyChanged += OnWindowChanged;
        view.IsVisibleChanged += OnVisibleChanged;
        if (Configuration.Toolbar?.Toolbar is { } toolbar)
        {
            _parts.Panes.SetToolbar(Id, ModelMenus.PlaceOf(_texts.Extension, toolbar));
        }

        return view;
    }

    private static PaneSide SideOf(ToolWindowConfiguration configuration) => (configuration.Placement.ToString(), configuration.DockDirection) switch
    {
        ("DocumentWell", _) => PaneSide.Document,
        (_, Dock.Left)      => PaneSide.Left,
        (_, Dock.Right)     => PaneSide.Right,
        _                   => PaneSide.Bottom
    };

    private string TitleOr(string other) => _texts.Of(Window.Title) is { Length: > 0 } title ? title : other;

    private void ShowOrHide(bool isWanted)
    {
        if (isWanted)
        {
            _parts.Panes.Show(Id);
        }
        else
        {
            _parts.Panes.Close(Id);
        }
    }

    private void OnWindowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Window.Title))
        {
            ThreadHelper.Generic.BeginInvoke(() => _parts.Panes.SetTitle(Id, TitleOr(Id)));
        }
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        _ = _work.AddAsync(() => e.NewValue is true ? Window.OnShowAsync(CancellationToken.None) : Window.OnHideAsync(CancellationToken.None));
}
