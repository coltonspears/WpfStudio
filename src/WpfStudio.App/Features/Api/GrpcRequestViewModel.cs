using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Grpc;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>A method in the Method box: <c>GetOrder (unary)</c>, and whether it can be called.</summary>
public sealed record GrpcMethodChoice(string Name, string Label, bool CanCall, string CannotCallReason)
{
    public override string ToString() => Label;
}

/// <summary>One message of a server stream, as it arrived.</summary>
public sealed class GrpcStreamEntry(int number, DateTime at, string json, int bytes)
{
    public int Number { get; } = number;
    public string Time { get; } = at.ToString("HH:mm:ss.fff", CultureInfo.CurrentCulture);
    public string Json { get; } = json;
    public string Heading => $"#{Number.ToString(CultureInfo.CurrentCulture)} · {Time} · {ApiResponseViewModel.FormatSize(bytes)}";
}

/// <summary>
/// The gRPC section of a request: where its descriptors come from (.proto files or server reflection), the service and
/// method chosen from them, the deadline, and the messages of a server stream as they arrive. Descriptors are read
/// only when the section is shown or the request is sent, never at startup; reflection asks the server only when the
/// person loads it or sends.
/// </summary>
public sealed partial class GrpcRequestViewModel : ObservableObject
{
    /// <summary>The most stream messages listed; the oldest go first.</summary>
    public const int MaxStreamEntries = 2000;
    private readonly ApiClientViewModel _owner;
    private readonly ApiRequestTabViewModel _tab;
    private readonly IMessenger _messenger;
    private string _service = "";
    private string _method = "";
    private string _lastTemplate = "";
    private bool _refreshing;
    private CancellationTokenSource? _loading;

    internal GrpcRequestViewModel(ApiClientViewModel owner, ApiRequestTabViewModel tab)
    {
        _owner = owner;
        _tab = tab;
        _messenger = owner.Messenger;
    }

    public ObservableCollection<string> ProtoFiles { get; } = [];
    public ObservableCollection<string> ImportFolders { get; } = [];
    public ObservableCollection<string> Services { get; } = [];
    public ObservableCollection<GrpcMethodChoice> Methods { get; } = [];
    public ObservableCollection<GrpcStreamEntry> StreamMessages { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesFiles))]
    public partial bool UseReflection { get; set; }

    [ObservableProperty]
    public partial string? SelectedService { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCall))]
    [NotifyPropertyChangedFor(nameof(CannotCallReason))]
    public partial GrpcMethodChoice? SelectedMethod { get; set; }

    /// <summary>The deadline in seconds as typed; empty for none.</summary>
    [ObservableProperty]
    public partial string DeadlineText { get; set; } = "";

    /// <summary>What was loaded, or what went wrong, in a sentence.</summary>
    [ObservableProperty]
    public partial string DescriptorStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool DescriptorFailed { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial string StreamSummary { get; set; } = "";

    /// <summary>The descriptors in use; null until loaded.</summary>
    public GrpcProtoSet? Descriptors { get; private set; }
    public bool UsesFiles => !UseReflection;
    public bool HasStream => StreamMessages.Count > 0 || StreamSummary.Length > 0;
    public bool CanCall => SelectedMethod?.CanCall != false;
    public string CannotCallReason => SelectedMethod is { CanCall: false } method ? method.CannotCallReason : "";
    public double? DeadlineSeconds => double.TryParse(DeadlineText.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var seconds) && seconds > 0 && double.IsFinite(seconds) ? seconds : null;

    // ------------------------------------------------------------------ the request model

    internal void Load(GrpcRequestSettings? settings)
    {
        _refreshing = true;
        try
        {
            ProtoFiles.Clear();
            ImportFolders.Clear();
            Services.Clear();
            Methods.Clear();
            Descriptors = null;
            foreach (var path in settings?.ProtoFiles ?? []) ProtoFiles.Add(path);
            foreach (var path in settings?.ImportFolders ?? []) ImportFolders.Add(path);
            UseReflection = settings?.UseReflection == true;
            _service = settings?.Service ?? "";
            _method = settings?.Method ?? "";
            DeadlineText = settings?.DeadlineSeconds is { } seconds ? seconds.ToString(CultureInfo.CurrentCulture) : "";
            // Until the descriptors are read, the boxes show the saved names so nothing is lost.
            if (_service.Length > 0)
            {
                Services.Add(_service);
                SelectedService = _service;
            }
            if (_method.Length > 0)
            {
                var saved = new GrpcMethodChoice(_method, _method, true, "");
                Methods.Add(saved);
                SelectedMethod = saved;
            }
            DescriptorStatus = "";
            DescriptorFailed = false;
        }
        finally
        {
            _refreshing = false;
        }
        _messenger.Send(new RequestGrpcCallabilityChangedMessage(this));
    }

    /// <summary>The section as saved; null when nothing about gRPC was ever set, so other requests stay as they were.</summary>
    internal GrpcRequestSettings? ToModel()
    {
        if (!_tab.BodyEditor.HasGrpcBody && ProtoFiles.Count == 0 && ImportFolders.Count == 0 && !UseReflection && _service.Length == 0 && _method.Length == 0)
        {
            return null;
        }
        return new GrpcRequestSettings
        {
            ProtoFiles = [.. ProtoFiles],
            ImportFolders = [.. ImportFolders],
            UseReflection = UseReflection,
            Service = _service,
            Method = _method,
            DeadlineSeconds = DeadlineSeconds,
        };
    }

    partial void OnUseReflectionChanged(bool value)
    {
        if (_refreshing) return;
        _messenger.Send(new RequestBodyEditedMessage(_tab.BodyEditor));
        Descriptors = null;
        if (value)
        {
            DescribeIdle();
        }
        else
        {
            EnsureLoaded();
        }
    }

    partial void OnDeadlineTextChanged(string value)
    {
        if (!_refreshing)
        {
            _messenger.Send(new RequestBodyEditedMessage(_tab.BodyEditor));
        }
    }

    partial void OnSelectedServiceChanged(string? value)
    {
        if (_refreshing || value is null) return;
        var serviceChanged = value != _service;
        _service = value;
        FillMethods(null, serviceChanged);
        _messenger.Send(new RequestBodyEditedMessage(_tab.BodyEditor));
    }

    partial void OnSelectedMethodChanged(GrpcMethodChoice? value)
    {
        _messenger.Send(new RequestGrpcCallabilityChangedMessage(this));
        if (_refreshing || value is null) return;
        _method = value.Name;
        _messenger.Send(new RequestBodyEditedMessage(_tab.BodyEditor));
        FillTemplate(force: false);
    }

    // ------------------------------------------------------------------ descriptors

    /// <summary>Reads the .proto files if they have not been read yet. Reflection waits to be asked, as it calls the server.</summary>
    internal void EnsureLoaded()
    {
        if (Descriptors is not null || IsLoading) return;
        if (UseReflection || ProtoFiles.Count == 0)
        {
            DescribeIdle();
            return;
        }
        LoadAsync().Forget(fault => DescriptorStatus = "The descriptors could not be read: " + fault.Message);
    }

    private void DescribeIdle()
    {
        if (Descriptors is not null) return;
        DescriptorFailed = false;
        DescriptorStatus = UseReflection
            ? "Load the services from the server, or send: the server is asked for its descriptors then."
            : ProtoFiles.Count == 0 ? "Add the .proto file that describes the service." : "";
    }

    /// <summary>Reads the descriptors again: from the files, or from the server.</summary>
    [RelayCommand]
    private Task LoadAsync() => LoadDescriptorsAsync(CancellationToken.None);

    /// <summary>The descriptors for a send: those loaded, or loaded now. Throws <see cref="GrpcDescriptorException"/> or <see cref="ApiRequestException"/>.</summary>
    internal async Task<GrpcProtoSet> DescriptorsForSendAsync(ApiClientViewModel.GrpcCall call, CancellationToken cancellationToken)
    {
        if (Descriptors is { } loaded) return loaded;
        var set = await LoadDescriptorsAsync(cancellationToken, call);
        return set ?? throw new GrpcDescriptorException(DescriptorStatus.Length > 0 ? DescriptorStatus : "The descriptors could not be loaded.");
    }

    private async Task<GrpcProtoSet?> LoadDescriptorsAsync(CancellationToken cancellationToken, ApiClientViewModel.GrpcCall? call = null)
    {
        _loading?.Cancel();
        _loading?.Dispose();
        var mine = _loading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        IsLoading = true;
        DescriptorFailed = false;
        DescriptorStatus = UseReflection ? "Asking the server for its services…" : "Reading the .proto files…";
        try
        {
            var set = await _owner.LoadGrpcDescriptorsAsync(_tab, mine.Token, call);
            if (!ReferenceEquals(mine, _loading)) return set;
            Descriptors = set;
            var methods = set.Services.Sum(service => service.Methods.Count);
            DescriptorStatus = $"{Count(set.Services.Count, "service")} and {Count(methods, "method")} from {(UseReflection ? "server reflection" : Count(set.Files.Count, "file"))}.";
            FillServices();
            return set;
        }
        catch (Exception exception) when (exception is GrpcDescriptorException or ApiRequestException)
        {
            if (ReferenceEquals(mine, _loading))
            {
                DescriptorFailed = true;
                DescriptorStatus = exception.Message;
            }
            if (cancellationToken.CanBeCanceled) throw;
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            if (ReferenceEquals(mine, _loading)) IsLoading = false;
        }
    }

    private static string Count(int count, string what) => count.ToString(CultureInfo.CurrentCulture) + " " + what + (count == 1 ? "" : "s");

    private void FillServices()
    {
        if (Descriptors is not { } set) return;
        var previous = _service;
        _refreshing = true;
        try
        {
            Services.Clear();
            foreach (var service in set.Services) Services.Add(service.FullName);
            if (!Services.Contains(_service)) _service = Services.FirstOrDefault() ?? "";
            SelectedService = _service.Length == 0 ? null : _service;
        }
        finally
        {
            _refreshing = false;
        }
        FillMethods(_method, serviceChanged: _service != previous);
    }

    /// <summary>
    /// Lists the chosen service's methods and selects <paramref name="keep"/> when it is one, or the first. A method of
    /// another service is another method even with the same name, so its template replaces the message (unless edited).
    /// </summary>
    private void FillMethods(string? keep, bool serviceChanged)
    {
        var service = Descriptors?.FindService(_service);
        var before = _method;
        _refreshing = true;
        try
        {
            Methods.Clear();
            foreach (var method in service?.Methods ?? []) Methods.Add(new GrpcMethodChoice(method.Name, method.Label, method.CanCall, method.CannotCallReason));
            var chosen = Methods.FirstOrDefault(choice => choice.Name == keep) ?? Methods.FirstOrDefault();
            _method = chosen?.Name ?? "";
            SelectedMethod = chosen;
        }
        finally
        {
            _refreshing = false;
        }
        _messenger.Send(new RequestGrpcCallabilityChangedMessage(this));
        if (_method != before || serviceChanged)
        {
            _messenger.Send(new RequestBodyEditedMessage(_tab.BodyEditor));
            FillTemplate(force: false);
        }
        else if (_tab.BodyEditor.Body.Trim().Length == 0)
        {
            FillTemplate(force: false);
        }
    }

    /// <summary>
    /// Fills the message with the method's template. Unless forced, a message the person has edited is kept, and
    /// only an empty one or the previous method's untouched template is replaced.
    /// </summary>
    private void FillTemplate(bool force)
    {
        var method = Descriptors?.FindMethod(_service, _method);
        if (method is null) return;
        var template = GrpcTemplate.For(method.Input);
        if (!force && _tab.BodyEditor.Body.Trim().Length > 0 && _tab.BodyEditor.Body != _lastTemplate)
        {
            _owner.Report($"The message was kept. Press Reset message for {method.Input.Name}'s shape.");
            return;
        }
        _lastTemplate = template;
        _tab.BodyEditor.Body = template;
    }

    [RelayCommand]
    private void ResetMessage()
    {
        if (Descriptors is null)
        {
            _owner.Report(UseReflection ? "Load the services from the server first." : "Add the .proto file first.");
            return;
        }
        FillTemplate(force: true);
    }

    // ------------------------------------------------------------------ proto files

    [RelayCommand]
    private async Task AddProtoFileAsync()
    {
        var path = await _owner.PickProtoFileAsync();
        if (path is null || ProtoFiles.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        ProtoFiles.Add(path);
        FilesChanged();
    }

    [RelayCommand]
    private void RemoveProtoFile(string? path)
    {
        if (path is null || !ProtoFiles.Remove(path)) return;
        FilesChanged();
    }

    [RelayCommand]
    private async Task AddImportFolderAsync()
    {
        var path = await _owner.PickFolderAsync("Choose a folder the .proto files import from", ProtoFiles.Select(Path.GetDirectoryName).FirstOrDefault());
        if (path is null || ImportFolders.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        ImportFolders.Add(path);
        FilesChanged();
    }

    [RelayCommand]
    private void RemoveImportFolder(string? path)
    {
        if (path is null || !ImportFolders.Remove(path)) return;
        FilesChanged();
    }

    private void FilesChanged()
    {
        _messenger.Send(new RequestBodyEditedMessage(_tab.BodyEditor));
        Descriptors = null;
        if (ProtoFiles.Count == 0)
        {
            DescribeIdle();
            return;
        }
        LoadAsync().Forget(fault => DescriptorStatus = "The descriptors could not be read: " + fault.Message);
    }

    // ------------------------------------------------------------------ a server stream

    internal void BeginStream()
    {
        StreamMessages.Clear();
        Received = 0;
        _streamOpen = true;
        StreamSummary = "Waiting for the first message…";
        OnPropertyChanged(nameof(HasStream));
    }

    internal void ClearStream()
    {
        _streamOpen = false;
        if (StreamMessages.Count == 0 && StreamSummary.Length == 0) return;
        StreamMessages.Clear();
        StreamSummary = "";
        OnPropertyChanged(nameof(HasStream));
    }

    // Messages are posted to this thread, so the last can come after the call has ended; the end's summary stays.
    private bool _streamOpen;

    /// <summary>How many messages the stream being shown has brought, including any no longer listed.</summary>
    internal int Received { get; private set; }

    internal void StreamReceived(GrpcDecodedMessage message, DateTime at)
    {
        Received++;
        var text = message.Text;
        StreamMessages.Add(new GrpcStreamEntry(Received, at, text, System.Text.Encoding.UTF8.GetByteCount(text)));
        while (StreamMessages.Count > MaxStreamEntries) StreamMessages.RemoveAt(0);
        if (_streamOpen) StreamSummary = Received == 1 ? "1 message so far" : Received.ToString("N0", CultureInfo.CurrentCulture) + " messages so far";
        if (Received == 1) OnPropertyChanged(nameof(HasStream));
    }

    internal void EndStream(string summary)
    {
        _streamOpen = false;
        StreamSummary = summary;
        OnPropertyChanged(nameof(HasStream));
    }
}
