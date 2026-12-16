using System.Net;
using Polly.CircuitBreaker;
using Proton.Drive.Shared.Client;

namespace Proton.Drive.Sdk.Sync.Client.Configuration;

/// <summary>
/// Decides which HTTP request failures are transient, so that sending the request again later may succeed:
/// a network error, a timeout, HTTP 408, 429 and 5xx.
/// </summary>
internal static class TransientHttpFailure
{
    public static bool IsTransient(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or >= HttpStatusCode.InternalServerError and < (HttpStatusCode)600;
    }

    public static bool IsTransient(Exception exception)
    {
        return exception is HttpRequestException or BrokenCircuitException or TimeoutException;
    }

    /// <summary>
    /// Decides whether the failure an API client reported is transient. A failure with a response is classified
    /// by its HTTP status code. Otherwise, the HTTP client exception was mapped to a response code, and kept as the inner exception.
    /// </summary>
    public static bool IsTransient(ApiException exception)
    {
        if (exception.HttpStatusCode is not 0)
        {
            return IsTransient(exception.HttpStatusCode);
        }

        return exception.ResponseCode is ResponseCode.Timeout or ResponseCode.Offline or ResponseCode.NetworkError or ResponseCode.ServerError
            || (exception.InnerException is { } innerException && IsTransient(innerException));
    }

    /// <summary>
    /// Decides whether the request that an API client reported as failed got no response, e.g. offline,
    /// with a network error or a timeout: the failure is transient and has no HTTP status code.
    /// </summary>
    public static bool IsWithoutResponse(ApiException exception)
    {
        return exception.HttpStatusCode is 0 && IsTransient(exception);
    }
}
