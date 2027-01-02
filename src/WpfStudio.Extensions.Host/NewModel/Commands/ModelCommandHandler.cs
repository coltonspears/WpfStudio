using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Host.NewModel.Conditions;
using WpfStudio.Extensions.Translation;
using ICommandHandler = WpfStudio.Extensibility.Contributions.ICommandHandler;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.NewModel.Commands;

/// <summary>
/// Runs a command of an extension in the background, as Visual Studio does.
/// </summary>
/// <param name="command">The command.</param>
/// <param name="texts">The texts of the extension.</param>
/// <param name="conditions">Knows when the command is shown.</param>
/// <param name="takeContext">Notes what is active.</param>
internal sealed class ModelCommandHandler(Command command, ModelTexts texts, ModelConditions conditions, Func<IClientContext> takeContext) : ICommandHandler
{
    private Task? _preparing;
    private int _runningCount;

    /// <summary>
    /// Lets the command get ready. Only the first call does something.
    /// </summary>
    /// <returns>Ends when it is ready.</returns>
    public Task PrepareAsync() => _preparing ??= Task.Run(() => command.InitializeAsync(CancellationToken.None));

    /// <summary>
    /// Keeps the command in the window up to date.
    /// </summary>
    /// <param name="contributed">The command in the window.</param>
    public void Follow(ContributedCommand contributed)
    {
        Refresh(contributed);
        command.PropertyChanged += (_, _) => ThreadHelper.Generic.BeginInvoke(() => Refresh(contributed));
    }

    /// <inheritdoc/>
    public void Refresh(ContributedCommand contributed)
    {
        var configuration = command.CommandConfiguration;
        contributed.Title = MenuTitle.Plain(texts.Of(command.DisplayName ?? configuration.DisplayName));
        contributed.Detail = texts.Of(command.TooltipText ?? configuration.TooltipText);
        contributed.IsVisible = command.VisibleState ?? conditions.IsMet(configuration.VisibleWhen);
        contributed.IsEnabled = (command.EnabledState ?? conditions.IsMet(configuration.EnabledWhen)) && !(command.IsOffWhileRunning && _runningCount > 0);
        contributed.IsChecked = command is ToggleCommand { IsChecked: true };
    }

    /// <inheritdoc/>
    public async Task RunAsync(ContributedCommand contributed, string? argument, CancellationToken cancellationToken = default)
    {
        var context = takeContext();
        _runningCount++;
        Refresh(contributed);
        try
        {
            await PrepareAsync();
            await Task.Run(() => command.ExecuteCommandAsync(context, cancellationToken), cancellationToken);
        }
        finally
        {
            _runningCount--;
            Refresh(contributed);
        }
    }
}
