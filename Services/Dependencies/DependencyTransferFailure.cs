using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using IDM_UltraV3Pro.Infrastructure;

namespace IDM_UltraV3Pro.Services.Dependencies;

internal sealed record DependencyTransferFailure(string Code, string Message, bool Retryable)
{
    internal static DependencyTransferFailure Classify(Exception error, bool reading)
    {
        if (error is TransferRejectedException rejected)
        {
            return new(rejected.Code, UiText.Get(rejected.Message), false);
        }

        if (error is HttpRequestException { StatusCode: { } status })
        {
            bool transient = status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
                (int)status is >= 500 and <= 599;
            return new($"HTTP_{(int)status}", UiText.Get(transient ? "ToolBusy" : "ToolRefused"), transient);
        }

        if (Contains<AuthenticationException>(error))
        {
            return new("TLS_AUTH", UiText.Get("ToolTls"), false);
        }

        if (Contains<TimeoutException>(error) || error is OperationCanceledException)
        {
            return new(reading ? "READ_TIMEOUT" : "CONNECT_TIMEOUT", UiText.Get("ToolTimeout"), true);
        }

        if (error is HttpIOException { HttpRequestError: HttpRequestError.ResponseEnded } or EndOfStreamException)
        {
            return new("RESPONSE_ENDED", UiText.Get("ToolInterrupted"), true);
        }

        if (error is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError })
        {
            return new("DNS_FAILED", UiText.Get("ToolNetwork"), true);
        }

        if (Contains<SocketException>(error) || error is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError })
        {
            return new("CONNECTION_LOST", UiText.Get("ToolInterrupted"), true);
        }

        if (error is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError })
        {
            return new("TLS_FAILED", UiText.Get("ToolTls"), false);
        }

        if (error is HttpRequestException or HttpIOException)
        {
            return new("NETWORK_ERROR", UiText.Get("ToolNetwork"), true);
        }

        return new("PACKAGE_IO", UiText.Get("ToolStorage"), false);
    }

    private static bool Contains<T>(Exception? error) where T : Exception
    {
        while (error != null)
        {
            if (error is T)
            {
                return true;
            }

            error = error.InnerException;
        }

        return false;
    }
}

internal sealed class TransferRejectedException(string code, string messageKey) : Exception(messageKey)
{
    internal string Code { get; } = code;
}
