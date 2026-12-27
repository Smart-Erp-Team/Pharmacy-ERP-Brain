using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Features.Identity.DTOs;

namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Typed <see cref="HttpClient"/> wrapper communicating with the Cloud Stage 2 synchronization endpoints
/// using strict Blueprint v1.1 <c>snake_case</c> JSON and string-only enums, propagating
/// <c>X-Branch-Enrollment-Token</c> (never logged) and W3C <c>traceparent</c>.
/// </summary>
public sealed class CloudSyncHttpClient : ICloudSyncHttpClient
{
    public const string EnrollmentTokenHeaderName = "X-Branch-Enrollment-Token";
    public const string TraceparentHeaderName = "traceparent";

    /// <summary>
    /// Shared wire-contract serializer enforcing exact <c>snake_case</c> naming and string-only enums
    /// matching <c>PharmacyERP.Api.DependencyInjection.ApiJsonSerializerOptions</c>.
    /// </summary>
    internal static readonly JsonSerializerOptions WireJsonOptions = CreateWireJsonOptions();

    private readonly HttpClient _httpClient;
    private readonly BranchSyncWorkerOptions _options;
    private readonly ILogger<CloudSyncHttpClient> _logger;
    private readonly IBranchNodeStateStore? _stateStore;

    public CloudSyncHttpClient(
        HttpClient httpClient,
        IOptions<BranchSyncWorkerOptions> options,
        ILogger<CloudSyncHttpClient> logger,
        IBranchNodeStateStore? stateStore = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _stateStore = stateStore;
    }

    /// <inheritdoc />
    public async Task<CloudSyncHttpResult<SyncOperationBatchResponse>> PushOperationsAsync(
        SyncOperationBatchRequest request,
        string? traceparent = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var requestUri = BuildRequestUri("api/v1/sync/operations");
        using var message = CreateRequestMessage(HttpMethod.Post, requestUri, traceparent);
        var jsonBody = JsonSerializer.Serialize(request, WireJsonOptions);
        message.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        return await SendAndClassifyAsync<SyncOperationBatchResponse>(message, "POST /api/v1/sync/operations", ct);
    }

    /// <inheritdoc />
    public async Task<CloudSyncHttpResult<SyncBootstrapResponse>> GetBootstrapAsync(
        Guid branchId,
        string? traceparent = null,
        CancellationToken ct = default)
    {
        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId is required.", nameof(branchId));
        }

        var relativePath = string.Create(
            CultureInfo.InvariantCulture,
            $"api/v1/sync/bootstrap?branch_id={branchId:D}");
        var requestUri = BuildRequestUri(relativePath);
        using var message = CreateRequestMessage(HttpMethod.Get, requestUri, traceparent);

        return await SendAndClassifyAsync<SyncBootstrapResponse>(message, "GET /api/v1/sync/bootstrap", ct);
    }

    /// <inheritdoc />
    public async Task<CloudSyncHttpResult<SyncChangesResponse>> GetChangesAsync(
        Guid branchId,
        string? sinceCursor,
        int limit,
        string? traceparent = null,
        CancellationToken ct = default)
    {
        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId is required.", nameof(branchId));
        }

        var effectiveLimit = Math.Clamp(limit <= 0 ? 100 : limit, 1, 200);
        var relativePath = string.Create(
            CultureInfo.InvariantCulture,
            $"api/v1/sync/changes?branch_id={branchId:D}&limit={effectiveLimit}");

        if (!string.IsNullOrEmpty(sinceCursor))
        {
            relativePath = $"{relativePath}&since_cursor={Uri.EscapeDataString(sinceCursor)}";
        }

        var requestUri = BuildRequestUri(relativePath);
        using var message = CreateRequestMessage(HttpMethod.Get, requestUri, traceparent);

        return await SendAndClassifyAsync<SyncChangesResponse>(message, "GET /api/v1/sync/changes", ct);
    }

    /// <inheritdoc />
    public async Task<CloudSyncHttpResult<RedeemBranchEnrollmentResponse>> RedeemBranchEnrollmentAsync(
        string enrollmentToken,
        string cloudBaseUrl,
        string? traceparent = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(enrollmentToken))
        {
            throw new ArgumentException("Enrollment token is required.", nameof(enrollmentToken));
        }

        if (string.IsNullOrWhiteSpace(cloudBaseUrl))
        {
            throw new ArgumentException("Cloud base URL is required.", nameof(cloudBaseUrl));
        }

        var requestUri = BuildRequestUri("api/v1/branch-enrollment", baseUrlOverride: cloudBaseUrl);
        using var message = CreateRequestMessage(HttpMethod.Post, requestUri, traceparent, includeEnrollmentToken: false);
        var payload = new RedeemBranchEnrollmentRequest { Token = enrollmentToken.Trim() };
        var jsonBody = JsonSerializer.Serialize(payload, WireJsonOptions);
        message.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        return await SendAndClassifyAsync<RedeemBranchEnrollmentResponse>(message, "POST /api/v1/branch-enrollment", ct);
    }

    /// <inheritdoc />
    public async Task<CloudSyncHttpResult<RefreshBranchCredentialResponse>> RefreshCredentialAsync(
        string? idempotencyKey = null,
        string? traceparent = null,
        CancellationToken ct = default)
    {
        var requestUri = BuildRequestUri("api/v1/sync/credential/refresh");
        using var message = CreateRequestMessage(HttpMethod.Post, requestUri, traceparent);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            message.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey.Trim());
        }

        return await SendAndClassifyAsync<RefreshBranchCredentialResponse>(
            message,
            "POST /api/v1/sync/credential/refresh",
            ct);
    }

    /// <inheritdoc />
    public async Task<CloudSyncHttpResult<SyncOperationsStatusResponse>> GetOperationsStatusAsync(
        Guid branchId,
        IReadOnlyCollection<Guid> operationIds,
        string? traceparent = null,
        CancellationToken ct = default)
    {
        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId is required.", nameof(branchId));
        }

        ArgumentNullException.ThrowIfNull(operationIds);

        var distinctIds = operationIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            throw new ArgumentException("At least one operationId is required.", nameof(operationIds));
        }

        var queryBuilder = new StringBuilder();
        queryBuilder.Append(string.Create(CultureInfo.InvariantCulture, $"api/v1/sync/operations/status?branch_id={branchId:D}"));
        foreach (var operationId in distinctIds)
        {
            queryBuilder.Append(string.Create(CultureInfo.InvariantCulture, $"&operation_ids={operationId:D}"));
        }

        var requestUri = BuildRequestUri(queryBuilder.ToString());
        using var message = CreateRequestMessage(HttpMethod.Get, requestUri, traceparent);

        return await SendAndClassifyAsync<SyncOperationsStatusResponse>(
            message,
            "GET /api/v1/sync/operations/status",
            ct);
    }

    private Uri BuildRequestUri(string relativePath, string? baseUrlOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(baseUrlOverride)
            && Uri.TryCreate(baseUrlOverride.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var explicitBaseUri))
        {
            return new Uri(explicitBaseUri, relativePath);
        }

        var dynamicState = _stateStore?.GetCurrentState();
        var hasStaticEnrollmentToken = !string.IsNullOrWhiteSpace(_options.EnrollmentToken);

        // When the node is dynamically self-enrolled (no static EnrollmentToken), prefer its persisted CloudBaseUrl
        // so live activation can override or supply the Cloud hub URL without process restart.
        if (!hasStaticEnrollmentToken
            && !string.IsNullOrWhiteSpace(dynamicState?.CloudBaseUrl)
            && Uri.TryCreate(dynamicState.CloudBaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var dynamicBaseUri))
        {
            return new Uri(dynamicBaseUri, relativePath);
        }

        if (_httpClient.BaseAddress is not null)
        {
            return new Uri(relativePath, UriKind.Relative);
        }

        if (!string.IsNullOrWhiteSpace(_options.CloudBaseUrl)
            && Uri.TryCreate(_options.CloudBaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var configuredBaseUri))
        {
            return new Uri(configuredBaseUri, relativePath);
        }

        if (!string.IsNullOrWhiteSpace(dynamicState?.CloudBaseUrl)
            && Uri.TryCreate(dynamicState.CloudBaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var fallbackDynamicBaseUri))
        {
            return new Uri(fallbackDynamicBaseUri, relativePath);
        }

        throw new InvalidOperationException(
            "Cloud sync BaseAddress is not configured. Set Sync:CloudBaseUrl or activate the BranchLocal node before invoking CloudSyncHttpClient.");
    }

    private HttpRequestMessage CreateRequestMessage(
        HttpMethod method,
        Uri requestUri,
        string? traceparent,
        bool includeEnrollmentToken = true)
    {
        var request = new HttpRequestMessage(method, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        if (includeEnrollmentToken)
        {
            var effectiveToken = !string.IsNullOrWhiteSpace(_options.EnrollmentToken)
                ? _options.EnrollmentToken.Trim()
                : _stateStore?.GetCurrentState()?.RuntimeCredential;

            if (!string.IsNullOrWhiteSpace(effectiveToken))
            {
                // Never log the enrollment token value anywhere in diagnostics or exceptions (GA-014).
                request.Headers.TryAddWithoutValidation(EnrollmentTokenHeaderName, effectiveToken.Trim());
            }
        }

        var resolvedTraceparent = ResolveW3CTraceparent(traceparent);
        request.Headers.TryAddWithoutValidation(TraceparentHeaderName, resolvedTraceparent);

        return request;
    }

    private async Task<CloudSyncHttpResult<T>> SendAndClassifyAsync<T>(
        HttpRequestMessage request,
        string operationLabel,
        CancellationToken ct)
    {
        try
        {
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                if (string.IsNullOrWhiteSpace(responseBody))
                {
                    return CloudSyncHttpResult<T>.TransientFailure(
                        response.StatusCode,
                        "EMPTY_RESPONSE",
                        $"Cloud endpoint {operationLabel} returned an empty response body.");
                }

                try
                {
                    var payload = JsonSerializer.Deserialize<T>(responseBody, WireJsonOptions);
                    if (payload is null)
                    {
                        return CloudSyncHttpResult<T>.TransientFailure(
                            response.StatusCode,
                            "NULL_RESPONSE",
                            $"Cloud endpoint {operationLabel} deserialized to null.");
                    }

                    return CloudSyncHttpResult<T>.Success(payload, response.StatusCode);
                }
                catch (JsonException jsonException)
                {
                    _logger.LogWarning(
                        jsonException,
                        "Failed to deserialize successful Cloud sync response from {OperationLabel} (HTTP {StatusCode}).",
                        operationLabel,
                        (int)response.StatusCode);

                    return CloudSyncHttpResult<T>.TransientFailure(
                        response.StatusCode,
                        "DESERIALIZATION_ERROR",
                        $"Cloud endpoint {operationLabel} returned invalid JSON.");
                }
            }

            var errorEnvelope = TryParseErrorEnvelope(responseBody);
            var errorCode = errorEnvelope?.Error?.Code;
            var errorMessage = !string.IsNullOrWhiteSpace(errorEnvelope?.Error?.Message)
                ? errorEnvelope!.Error!.Message
                : response.ReasonPhrase ?? $"HTTP {(int)response.StatusCode}";

            if (response.StatusCode == HttpStatusCode.Conflict
                && string.Equals(errorCode, nameof(ErrorCode.SYNC_CURSOR_EXPIRED), StringComparison.Ordinal))
            {
                return CloudSyncHttpResult<T>.CursorExpired(errorMessage);
            }

            if (IsTransientStatusCode(response.StatusCode))
            {
                _logger.LogWarning(
                    "Transient Cloud sync HTTP failure on {OperationLabel}: HTTP {StatusCode} ({ErrorCode}).",
                    operationLabel,
                    (int)response.StatusCode,
                    errorCode ?? "TRANSIENT_HTTP_ERROR");

                return CloudSyncHttpResult<T>.TransientFailure(response.StatusCode, errorCode, errorMessage);
            }

            _logger.LogWarning(
                "Non-transient Cloud sync HTTP failure on {OperationLabel}: HTTP {StatusCode} ({ErrorCode}).",
                operationLabel,
                (int)response.StatusCode,
                errorCode ?? "HTTP_CLIENT_ERROR");

            return CloudSyncHttpResult<T>.NonTransientFailure(response.StatusCode, errorCode, errorMessage);
        }
        catch (HttpRequestException httpRequestException)
        {
            _logger.LogWarning(
                httpRequestException,
                "Transient network error during Cloud sync call {OperationLabel}.",
                operationLabel);

            return CloudSyncHttpResult<T>.TransientFailure(
                httpRequestException.StatusCode,
                "HTTP_REQUEST_ERROR",
                httpRequestException.Message);
        }
        catch (TaskCanceledException timeoutException) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(
                timeoutException,
                "Cloud sync HTTP request timed out during {OperationLabel}.",
                operationLabel);

            return CloudSyncHttpResult<T>.TransientFailure(
                HttpStatusCode.RequestTimeout,
                "HTTP_TIMEOUT",
                $"Cloud sync request {operationLabel} timed out.");
        }
    }

    private static bool IsTransientStatusCode(HttpStatusCode statusCode)
        => (int)statusCode >= 500
            || statusCode == HttpStatusCode.RequestTimeout
            || statusCode == HttpStatusCode.TooManyRequests;

    private static ApiErrorEnvelopeDto? TryParseErrorEnvelope(string? responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ApiErrorEnvelopeDto>(responseBody, WireJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string ResolveW3CTraceparent(string? providedTraceparent)
    {
        if (!string.IsNullOrWhiteSpace(providedTraceparent))
        {
            return providedTraceparent.Trim();
        }

        var ambientActivityId = Activity.Current?.Id;
        if (IsValidW3CTraceparent(ambientActivityId))
        {
            return ambientActivityId!;
        }

        Span<byte> traceBytes = stackalloc byte[16];
        Span<byte> spanBytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(traceBytes);
        RandomNumberGenerator.Fill(spanBytes);

        // Guard against the astronomically improbable all-zero trace/span id forbidden by W3C Trace Context.
        if (traceBytes.IndexOfAnyExcept((byte)0) < 0)
        {
            traceBytes[15] = 1;
        }

        if (spanBytes.IndexOfAnyExcept((byte)0) < 0)
        {
            spanBytes[7] = 1;
        }

        var traceIdHex = Convert.ToHexString(traceBytes).ToLowerInvariant();
        var spanIdHex = Convert.ToHexString(spanBytes).ToLowerInvariant();
        return $"00-{traceIdHex}-{spanIdHex}-01";
    }

    private static bool IsValidW3CTraceparent(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length != 55)
        {
            return false;
        }

        if (!candidate.StartsWith("00-", StringComparison.Ordinal)
            || candidate[35] != '-'
            || candidate[52] != '-')
        {
            return false;
        }

        return IsLowerHexSegment(candidate.AsSpan(3, 32))
            && IsLowerHexSegment(candidate.AsSpan(36, 16))
            && IsLowerHexSegment(candidate.AsSpan(53, 2));
    }

    private static bool IsLowerHexSegment(ReadOnlySpan<char> segment)
    {
        foreach (var character in segment)
        {
            var isHex = (character is >= '0' and <= '9') || (character is >= 'a' and <= 'f');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    private static JsonSerializerOptions CreateWireJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        return options;
    }
}
