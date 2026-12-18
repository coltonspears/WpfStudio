using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Models;
using WpfStudio.Api.Streams;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>A request's response history, its live stream or WebSocket connection, and the code it was found in.</summary>
public sealed partial class ApiRequestTabViewModel
{
    public const string HistorySection = "History", StreamSection = "Stream";

    public ApiHistoryViewModel History { get; }
    public ApiStreamViewModel Stream { get; }
    /// <summary>The code this request was made from by Find in solution, or null.</summary>
    public CodeLink? Code { get; private set; }
    public bool HasCode => Code is not null;
    public string CodeToolTip => Code is null ? "" : $"Go to the {Code.Kind.ToLowerInvariant()} this request was made from: {Path.GetFileName(Code.FilePath)}, line {Code.Line}";
    /// <summary>A ws:// or wss:// address, as typed or with its variables filled in: Send connects instead.</summary>
    public bool IsWebSocket => WebSocketSession.IsWebSocketAddress(UrlText) || WebSocketSession.IsWebSocketAddress(UrlPreview);
    public string SendLabel => IsWebSocket ? "Connect" : "Send";
    public string SendToolTip => IsWebSocket ? "Connect to the WebSocket (Ctrl+Enter)" : "Send (Ctrl+Enter)";
    /// <summary>The response area shows a response, or the History or Stream section chosen before any response arrived.</summary>
    public bool ShowResponsePanel => HasResponse || ResponseSection is HistorySection or StreamSection;

    private void LoadStreams(ApiRequest request)
    {
        Code = request.Code;
        Stream.LoadMessages(request.Messages);
        OnPropertyChanged(nameof(HasCode)); OnPropertyChanged(nameof(CodeToolTip));
    }

    private void AddressKindChanged() { OnPropertyChanged(nameof(IsWebSocket)); OnPropertyChanged(nameof(SendLabel)); OnPropertyChanged(nameof(SendToolTip)); }

    /// <summary>A saved WebSocket message was added or removed: the request has unsaved changes.</summary>
    internal void MessagesEdited() => Edited();

    partial void OnResponseChanged(ApiResponseViewModel? value) => OnPropertyChanged(nameof(ShowResponsePanel));

    partial void OnResponseSectionChanged(string value)
    {
        OnPropertyChanged(nameof(ShowResponsePanel));
        if (value == HistorySection) History.EnsureLoadedAsync().Forget(fault => _owner.Report("Response history could not be read: " + fault.Message));
    }

    [RelayCommand] private void ShowHistory() => ResponseSection = HistorySection;

    [RelayCommand]
    private void GoToCode()
    {
        if (Code is { } code) _owner.OpenCode(code.FilePath, code.Line, code.Column);
    }
}
