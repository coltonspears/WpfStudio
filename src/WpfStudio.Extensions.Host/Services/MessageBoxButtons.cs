using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The buttons of message boxes with the numbers that Windows gives for them.
/// </summary>
internal static class MessageBoxButtons
{
    private static readonly MessageBoxButton Ok = new("OK", 1);
    private static readonly MessageBoxButton Cancel = new("Cancel", 2);
    private static readonly MessageBoxButton Abort = new("Abort", 3);
    private static readonly MessageBoxButton Retry = new("Retry", 4);
    private static readonly MessageBoxButton Ignore = new("Ignore", 5);
    private static readonly MessageBoxButton Yes = new("Yes", 6);
    private static readonly MessageBoxButton No = new("No", 7);

    /// <summary>
    /// The buttons of a kind of message box.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The buttons, in order.</returns>
    public static IReadOnlyList<MessageBoxButton> Of(OLEMSGBUTTON kind) => kind switch
    {
        OLEMSGBUTTON.OLEMSGBUTTON_OKCANCEL             => [Ok, Cancel],
        OLEMSGBUTTON.OLEMSGBUTTON_ABORTRETRYIGNORE     => [Abort, Retry, Ignore],
        OLEMSGBUTTON.OLEMSGBUTTON_YESNOCANCEL          => [Yes, No, Cancel],
        OLEMSGBUTTON.OLEMSGBUTTON_YESNO                => [Yes, No],
        OLEMSGBUTTON.OLEMSGBUTTON_RETRYCANCEL          => [Retry, Cancel],
        _                                              => [Ok]
    };

    /// <summary>
    /// What closing the box without choosing counts as.
    /// </summary>
    /// <param name="buttons">The box's buttons.</param>
    /// <returns>The number of the button that changes the least.</returns>
    public static int ResultOfClosing(IReadOnlyList<MessageBoxButton> buttons) =>
        new[] { Cancel, No, Abort, Ok }.First(buttons.Contains).Result;
}
