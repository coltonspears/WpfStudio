using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;

namespace WpfStudio.Api.Load;

/// <summary>Why a request of a load run did not succeed; <see cref="None"/> when it did.</summary>
public enum ApiLoadFailure
{
    None,
    /// <summary>The server answered 400 or above, and the request has no tests of its own to say that is expected.</summary>
    HttpStatus,
    /// <summary>A test of the request's own failed.</summary>
    CheckFailed,
    TimedOut,
    /// <summary>The connection was refused, reset or closed before the response was complete.</summary>
    Connection,
    Dns,
    Tls,
    /// <summary>Cut off because the run stopped; counted apart, and not in the error rate.</summary>
    Cancelled,
    /// <summary>Anything else, such as a proxy that refused the request, a body file that went missing, or an address that a capture was to fill in and did not.</summary>
    Other,
    /// <summary>
    /// The response came back, but a test of the request reads its body, and the body is longer than a load run keeps
    /// (<see cref="ApiLoadRunnerOptions.MaxCheckedBodyBytes"/>): judging the test on the start of it would be a guess.
    /// Counted apart, neither as passed nor as an error, and not in the error rate.
    /// </summary>
    NotChecked,
}

/// <summary>Sorts what went wrong with a request into the kinds a load run reports.</summary>
public static class ApiLoadFailures
{
    /// <summary>The words for a kind, as the breakdown shows them.</summary>
    public static string Describe(ApiLoadFailure failure) => failure switch
    {
        ApiLoadFailure.None => "Succeeded",
        ApiLoadFailure.HttpStatus => "Error status (400 or above)",
        ApiLoadFailure.CheckFailed => "A test of the request failed",
        ApiLoadFailure.TimedOut => "Timed out",
        ApiLoadFailure.Connection => "Connection refused or reset",
        ApiLoadFailure.Dns => "Name not found (DNS)",
        ApiLoadFailure.Tls => "Secure connection failed (TLS)",
        ApiLoadFailure.Cancelled => "Cut off when the run stopped",
        ApiLoadFailure.NotChecked => "Not checked: body over 1 MB",
        _ => "Other failure",
    };

    /// <summary>The kind of failure an exception from sending or reading a response stands for.</summary>
    public static ApiLoadFailure Classify(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case HttpRequestException { HttpRequestError: var error } when Of(error) is { } kind:
                    return kind;
                case HttpIOException { HttpRequestError: var error } when Of(error) is { } kind:
                    return kind;
                case AuthenticationException:
                    return ApiLoadFailure.Tls;
                case SocketException socket:
                    return Of(socket.SocketErrorCode);
                case TimeoutException:
                    return ApiLoadFailure.TimedOut;
                case OperationCanceledException:
                    return ApiLoadFailure.Cancelled;
            }
        }
        // A stream that broke off with nothing more specific underneath is a connection that went away.
        return exception is IOException ? ApiLoadFailure.Connection : ApiLoadFailure.Other;
    }

    private static ApiLoadFailure? Of(HttpRequestError error) => error switch
    {
        HttpRequestError.NameResolutionError => ApiLoadFailure.Dns,
        HttpRequestError.SecureConnectionError => ApiLoadFailure.Tls,
        HttpRequestError.ConnectionError or HttpRequestError.ResponseEnded => ApiLoadFailure.Connection,
        // Unknown says nothing: look at what lies underneath.
        HttpRequestError.Unknown => null,
        // A proxy that refused the tunnel, a broken response, a protocol the server would not speak.
        _ => ApiLoadFailure.Other,
    };

    private static ApiLoadFailure Of(SocketError error) => error switch
    {
        SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData or SocketError.NoRecovery => ApiLoadFailure.Dns,
        SocketError.TimedOut => ApiLoadFailure.TimedOut,
        SocketError.ConnectionRefused or SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown or SocketError.NotConnected
            or SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.NetworkReset or SocketError.HostDown => ApiLoadFailure.Connection,
        SocketError.OperationAborted => ApiLoadFailure.Cancelled,
        _ => ApiLoadFailure.Connection,
    };

    /// <summary>Whether a status counts as a failure for a request with no tests of its own.</summary>
    public static bool IsErrorStatus(int status) => status >= (int)HttpStatusCode.BadRequest;
}
