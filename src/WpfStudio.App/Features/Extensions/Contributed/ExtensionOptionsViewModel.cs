using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// The settings of the installed extensions.
/// </summary>
public sealed partial class ExtensionOptionsViewModel : ObservableRecipient, IRecipient<ContributionsChangedMessage>, IRecipient<ShowOptionsPageMessage>
{
    private readonly IContributionRegistry _registry;

    /// <summary>
    /// Creates the view model.
    /// </summary>
    public ExtensionOptionsViewModel(IContributionRegistry registry, IMessenger messenger)
        : base(messenger)
    {
        _registry = registry;
        IsActive = true;
    }

    /// <summary>
    /// The pages, those of one category together.
    /// </summary>
    public ObservableCollection<ExtensionOptionsPageViewModel> Pages { get; } = [];

    /// <summary>
    /// Whether any extension has settings.
    /// </summary>
    [ObservableProperty]
    public partial bool HasPages { get; private set; }

    /// <summary>
    /// The page that shows.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(ResetCommand))]
    public partial ExtensionOptionsPageViewModel? Selected { get; set; }

    /// <summary>
    /// What came of the last action.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task OpenAsync(ExtensionOptionsPageViewModel? page) => page is null ? Task.CompletedTask : TryAsync(page, () => page.OpenAsync(), "");

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task SaveAsync() => Selected is { } page
        ? TryAsync(page, async () => Status = await page.SaveAsync() ? "Saved." : "The page did not accept a value.", null)
        : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task ResetAsync() => Selected is { } page ? TryAsync(page, () => page.ResetAsync(), "Back to the saved settings.") : Task.CompletedTask;

    /// <inheritdoc/>
    public void Receive(ShowOptionsPageMessage message) =>
        Selected = Pages.FirstOrDefault(page => string.Equals(page.Id, message.PageId, StringComparison.OrdinalIgnoreCase)) ?? Selected;

    /// <inheritdoc/>
    public void Receive(ContributionsChangedMessage message)
    {
        var known = Pages.ToDictionary(page => page.Id, StringComparer.OrdinalIgnoreCase);
        var selected = Selected;
        Pages.Clear();
        foreach (var page in _registry.OptionsPages.OrderBy(page => page.Category, StringComparer.CurrentCulture).ThenBy(page => page.Title, StringComparer.CurrentCulture))
        {
            Pages.Add(known.GetValueOrDefault(page.Id) ?? new ExtensionOptionsPageViewModel(page));
        }

        HasPages = Pages.Count > 0;
        Selected = selected is not null && Pages.Contains(selected) ? selected : null;
    }

    partial void OnSelectedChanged(ExtensionOptionsPageViewModel? value)
    {
        Status = "";
        OpenCommand.Execute(value);
    }

    private bool HasSelection() => Selected is not null;

    private async Task TryAsync(ExtensionOptionsPageViewModel page, Func<Task> action, string? status)
    {
        try
        {
            await action();
            Status = status ?? Status;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = error.Message;
            Messenger.Send(new ExtensionTroubleMessage(page.Owner, error));
        }
    }
}
