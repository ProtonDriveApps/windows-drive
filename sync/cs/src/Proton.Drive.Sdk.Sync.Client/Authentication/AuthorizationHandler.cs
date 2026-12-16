using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Proton.Drive.Shared.Client;
using Proton.Drive.Shared.Net.Http;

namespace Proton.Drive.Sdk.Sync.Client.Authentication;

internal sealed class AuthorizationHandler : DelegatingHandler
{
    private const string AuthenticationUrlBase = "/auth/v4";
    private const string SessionHeaderName = "x-pm-uid";
    private const string BearerAuthorizationSchema = "Bearer";

    private readonly Lazy<ISessionProvider> _sessionProvider;
    private readonly ILogger<AuthorizationHandler> _logger;

    public AuthorizationHandler(
        Lazy<ISessionProvider> sessionProvider,
        ILogger<AuthorizationHandler> logger)
    {
        _sessionProvider = sessionProvider;
        _logger = logger;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Existence of the session header indicates necessity to pass through the request without handling authorization,
        // the authorization header should already be set.
        return request.Headers.Authorization?.Scheme == BearerAuthorizationSchema && !request.Headers.Contains(SessionHeaderName)
                ? SendWithAuthorizationOrEndSessionAsync(request, cancellationToken)
                : base.SendAsync(request, cancellationToken);
    }

    private static async Task<ApiResponse?> GetApiResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode is < HttpStatusCode.BadRequest or >= HttpStatusCode.InternalServerError)
        {
            return null;
        }

        return await response.TryReadFromJsonAsync<ApiResponse?>(cancellationToken).ConfigureAwait(false);
    }

    private static bool IsAccountDisabled([NotNullWhen(true)] ApiResponse? apiResponse)
    {
        return apiResponse is { Code: ResponseCode.AccountDeleted or ResponseCode.AccountDisabled };
    }

    private async Task<HttpResponseMessage> SendWithAuthorizationOrEndSessionAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var (sessionId, response) = await SendWithAuthorizationAsync(request, cancellationToken).ConfigureAwait(false);

        var apiResponse = await GetApiResponseAsync(response, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            _sessionProvider.Value.HandleSessionEndedImplicitly(sessionId, apiResponse ?? new ApiResponse { Code = ResponseCode.Unauthorized });
        }
        else if (IsAccountDisabled(apiResponse))
        {
            _sessionProvider.Value.HandleSessionEndedImplicitly(sessionId, apiResponse);
        }

        return response;
    }

    private async Task<(string SessionId, HttpResponseMessage Response)> SendWithAuthorizationAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var (session, getRefreshedSessionAsync) = await _sessionProvider.Value.GetSessionAsync(cancellationToken).ConfigureAwait(false) ??
            throw new HttpRequestException("No session available for secure request.", null, HttpStatusCode.Unauthorized);

        if (session.IsEnding && !IsEndSessionRequest(request))
        {
            throw new HttpRequestException("Session being ended is not available for secure request.", null, HttpStatusCode.Unauthorized);
        }

        var response = await SetAuthorizationHeaderAndSendAsync(request, session, cancellationToken).ConfigureAwait(false);

        (session, response) = await RetryWithRefreshedSessionIfUnauthorizedAsync(request, response, session, getRefreshedSessionAsync, cancellationToken)
            .ConfigureAwait(false);

        return (session.Id, response);
    }

    private async Task<(Session Session, HttpResponseMessage Response)> RetryWithRefreshedSessionIfUnauthorizedAsync(
        HttpRequestMessage request,
        HttpResponseMessage response,
        Session session,
        Func<CancellationToken, Task<Session?>> getRefreshedSessionAsync,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized && EndpointWouldBenefitFromRefresh(request))
        {
            var refreshedSession = await getRefreshedSessionAsync.Invoke(cancellationToken).ConfigureAwait(false);

            // The session might have started ending while refreshing, it is then provided only to the request ending it
            if (refreshedSession is not null && (!refreshedSession.IsEnding || IsEndSessionRequest(request)))
            {
                session = refreshedSession;
                response = await SetAuthorizationHeaderAndSendAsync(request, refreshedSession, cancellationToken).ConfigureAwait(false);
            }
        }

        return (session, response);

        // Requests signing in obtain new tokens themselves, so retrying them with refreshed tokens cannot help
        static bool EndpointWouldBenefitFromRefresh(HttpRequestMessage request)
        {
            return GetAuthenticationPath(request) is not { } authenticationPath
                || authenticationPath is $"{AuthenticationUrlBase}/scopes" or $"{AuthenticationUrlBase}/sessions/forks"
                || IsEndSessionRequest(request);
        }
    }

    private static bool IsEndSessionRequest(HttpRequestMessage request)
    {
        return request.Method == HttpMethod.Delete && GetAuthenticationPath(request) is AuthenticationUrlBase;
    }

    /// <summary>
    /// Gets the path of the authentication endpoint, starting with <see cref="AuthenticationUrlBase"/>,
    /// or null when the request is not for an authentication endpoint.
    /// The API base URL might have a path prefix, e.g. "/api", which is not part of the returned path.
    /// </summary>
    private static string? GetAuthenticationPath(HttpRequestMessage request)
    {
        var path = request.RequestUri?.AbsolutePath ?? throw new InvalidOperationException("Request URI is not specified");

        var index = path.IndexOf(AuthenticationUrlBase, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var authenticationPath = path[index..];

        // The match must be whole path segments, e.g. "/auth/v4x" is not an authentication endpoint
        return authenticationPath.Length == AuthenticationUrlBase.Length || authenticationPath[AuthenticationUrlBase.Length] == '/'
            ? authenticationPath
            : null;
    }

    private async Task<HttpResponseMessage> SetAuthorizationHeaderAndSendAsync(HttpRequestMessage request, Session session, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue(request.Headers.Authorization?.Scheme ?? BearerAuthorizationSchema, session.AccessToken);

        var requestDidNotContainSessionHeader = !request.Headers.Remove(SessionHeaderName);
        request.Headers.Add(SessionHeaderName, session.Id);

        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var accessToken = request.Headers.Authorization?.Parameter;

                _logger.LogWarning(
                    "Failure response : ______ {Method} {Uri} - {StatusCode} (access token \"{AccessTokenFingerprint:x4}\")",
                    request.Method,
                    request.RequestUri,
                    (int)response.StatusCode,
                    accessToken?.GetHashCode() & 0xFFFF);
            }

            return response;
        }
        finally
        {
            if (requestDidNotContainSessionHeader)
            {
                // Existence of the session header prevents this handler from handling authorization.
                // We remove the header, so that if the same request is retried, it is handled the same way as before.
                request.Headers.Remove(SessionHeaderName);
            }
        }
    }
}
