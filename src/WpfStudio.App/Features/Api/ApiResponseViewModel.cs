using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Api.Grpc;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>A response as the response panel shows it, or why there is none.</summary>
public sealed partial class ApiResponseViewModel : ObservableObject
{
    private ApiResponseViewModel(ApiResponse? response, string? error)
    {
        Response = response;
        Error = error;
    }

    public static ApiResponseViewModel From(ApiResponse response) => new(response, null);
    public static ApiResponseViewModel Failed(string error) => new(null, error);

    public ApiResponse? Response { get; }
    public string? Error { get; }
    public bool HasResponse => Response is not null;
    public bool HasError => Error is not null;

    /// <summary>Show the body as received rather than indented.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Body))]
    public partial bool ShowRaw { get; set; }

    public string StatusText => GrpcStatusText ?? (Response is null ? "Error" : $"{Response.StatusCode} {Response.ReasonPhrase}");

    /// <summary>Success, Redirect, ClientError, ServerError or Error, for the status chip's colour.</summary>
    public string Tone => GrpcTone ?? Response?.StatusCode switch
    {
        >= 200 and < 300 => "Success",
        >= 300 and < 400 => "Redirect",
        >= 400 and < 500 => "ClientError",
        >= 500 => "ServerError",
        _ => "Error",
    };

    public string TimeText => Response is null ? "" : Response.ElapsedMilliseconds.ToString("N0", CultureInfo.CurrentCulture) + " ms";
    public string TimeDetail => Response is null ? "" : $"Headers after {Response.HeadersMilliseconds.ToString("N0", CultureInfo.CurrentCulture)} ms, body complete after {Response.ElapsedMilliseconds.ToString("N0", CultureInfo.CurrentCulture)} ms";
    public string SizeText => Response is null ? "" : FormatSize(Response.Body.LongLength) + (Response.Truncated ? " (truncated)" : "");
    public string Body => Response is null ? Error ?? "" : ShowRaw || Response.Pretty.Length == 0 ? Response.Text : Response.Pretty;
    public bool IsJson => Response?.IsJson == true;
    /// <summary>The highlighting the body gets: json, xml or text.</summary>
    public string Language => Response?.IsJson == true ? "json" : Response?.MediaType?.Contains("xml", StringComparison.OrdinalIgnoreCase) == true || Response?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) == true ? "xml" : "text";
    public IReadOnlyList<KeyValue> Headers => Response?.Headers ?? [];
    public IReadOnlyList<KeyValue> Cookies => Response?.Cookies ?? [];
    public string HeadersLabel => Headers.Count == 0 ? "" : Headers.Count.ToString(CultureInfo.CurrentCulture);
    public string CookiesLabel => Cookies.Count == 0 ? "" : Cookies.Count.ToString(CultureInfo.CurrentCulture);
    public string Warnings => Response is null ? "" : string.Join(Environment.NewLine, Response.Warnings);
    public bool HasWarnings => Response?.Warnings.Count > 0;
    public string Details => Response is null ? "" : $"{Response.HttpVersion} · {Response.Address} · {Response.Proxy}";

    public string SuggestedFileName => (Response?.MediaType ?? "") switch
    {
        var type when type.Contains("json", StringComparison.OrdinalIgnoreCase) => "response.json",
        var type when type.Contains("xml", StringComparison.OrdinalIgnoreCase) => "response.xml",
        var type when type.Contains("html", StringComparison.OrdinalIgnoreCase) => "response.html",
        var type when type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) => "response.txt",
        _ => "response.bin",
    };

    /// <summary>How the request's tests and captures went on this response.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChecks))]
    [NotifyPropertyChangedFor(nameof(ChecksSummary))]
    [NotifyPropertyChangedFor(nameof(ChecksTone))]
    [NotifyPropertyChangedFor(nameof(ChecksLabel))]
    public partial ChecksOutcome Checks { get; set; } = ChecksOutcome.Empty;

    public bool HasChecks => Checks.Tests.Count > 0 || Checks.Captures.Count > 0;

    /// <summary>"4 of 5 tests passed", or what was captured when there are no tests.</summary>
    public string ChecksSummary => Checks.Tests.Count > 0 ? Checks.Summary
        : Checks.Captures.Count(capture => capture.Captured) is var captured && captured == 1 ? "1 value captured" : captured + " values captured";

    public string ChecksTone => Checks.Tests.Count == 0 ? "Redirect" : Checks.AllPassed ? "Success" : "ServerError";
    /// <summary>"4/5" beside the Tests section of the response.</summary>
    public string ChecksLabel => Checks.Tests.Count == 0 ? "" : $"{Checks.Passed}/{Checks.Tests.Count}";

    /// <summary>A picture the response can be shown as: PNG, JPEG, GIF, BMP, TIFF or ICO received in full. SVG is shown as text.</summary>
    public bool IsImage => Response is { Truncated: false, Body.Length: > 0, MediaType: { } type } && type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) && !type.Contains("svg", StringComparison.OrdinalIgnoreCase);
    public byte[]? ImageBytes => IsImage ? Response!.Body : null;

    private string _treeError = "";

    /// <summary>The JSON body as a tree, built the first time it is asked for.</summary>
    public IReadOnlyList<JsonTreeNode> JsonRoots
    {
        get
        {
            if (field is not null)
            {
                return field;
            }
            if (Response is not { IsJson: true } response)
            {
                return field = [];
            }
            if (response.Body.LongLength > ResponseChecks.MaxJsonBytes)
            {
                _treeError = "The body is too large to show as a tree.";
                return field = [];
            }
            var root = JsonTree.Build(response.Text, out _treeError);
            return field = root is null ? [] : [root];
        }
    }

    public string JsonTreeError
    {
        get
        {
            _ = JsonRoots;
            return _treeError;
        }
    }

    internal static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => bytes.ToString(CultureInfo.CurrentCulture) + " B",
        < 1024 * 1024 => (bytes / 1024d).ToString("0.#", CultureInfo.CurrentCulture) + " KB",
        _ => (bytes / (1024d * 1024)).ToString("0.##", CultureInfo.CurrentCulture) + " MB",
    };

    // ------------------------------------------------------------------ gRPC replies

    private ApiResponseViewModel(GrpcReply reply) : this(reply.ToApiResponse(), null) => Grpc = reply;

    // A status without a reply yet: a stream arriving, or one cancelled.
    private static ApiResponseViewModel Placeholder(string status, string tone) => new((ApiResponse?)null, null) { GrpcStatusText = status, GrpcTone = tone };

    public static ApiResponseViewModel FromGrpc(GrpcReply reply) => new(reply);

    /// <summary>A server stream that is still arriving: its messages show in the Messages section.</summary>
    public static ApiResponseViewModel GrpcReceiving(GrpcMethod method) => Placeholder($"Receiving {method.Name}…", "Redirect");

    /// <summary>A server stream cancelled after some messages arrived: they stay in the Messages section.</summary>
    public static ApiResponseViewModel GrpcCancelled() => Placeholder("CANCELLED (1)", "ClientError");

    /// <summary>The gRPC reply this response came from, or null for an HTTP one.</summary>
    public GrpcReply? Grpc { get; }
    public bool IsGrpc => Grpc is not null || GrpcStatusText is not null;

    private string? GrpcStatusText
    {
        get => field ?? Grpc?.Status.Text;
        init;
    }

    // OK is success; a status the caller can act on (bad argument, not found, permission) is a client error; the rest are the server's.
    private string? GrpcTone
    {
        get => field ?? (Grpc?.Status.Code switch
        {
            null => null,
            0 => "Success",
            3 or 5 or 6 or 7 or 9 or 11 or 16 => "ClientError",
            1 => "Redirect",
            _ => "ServerError",
        });
        init;
    }
}
