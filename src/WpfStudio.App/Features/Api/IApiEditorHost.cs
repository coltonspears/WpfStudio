namespace WpfStudio.App.Features.Api;

/// <summary>
/// What the editors of a request ask of the API client they are shown in: a file, a name, the clipboard and the status line.
/// </summary>
public interface IApiEditorHost : IStatusReporter
{
    /// <summary>
    /// Copies <paramref name="text"/> and reports <paramref name="done"/>, or that another application holds the clipboard.
    /// </summary>
    void CopyText(string text, string done);

    /// <summary>
    /// Asks for a file of any kind. Null when none is chosen.
    /// </summary>
    Task<string?> PickFileAsync(string title);

    /// <summary>
    /// Asks for the .proto file that describes a service. Null when none is chosen.
    /// </summary>
    Task<string?> PickProtoFileAsync();

    /// <summary>
    /// Asks for a folder, starting in <paramref name="start"/> or else in the solution's folder. Null when none is chosen.
    /// </summary>
    Task<string?> PickFolderAsync(string title, string? start);

    /// <summary>
    /// Asks for a line of text. Null when the question is cancelled.
    /// </summary>
    Task<string?> PromptAsync(string title, string message, string defaultValue);
}
