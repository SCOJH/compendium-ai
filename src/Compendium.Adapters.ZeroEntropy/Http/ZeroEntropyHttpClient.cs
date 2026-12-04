// -----------------------------------------------------------------------
// <copyright file="ZeroEntropyHttpClient.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Text;
using Compendium.Adapters.ZeroEntropy.Configuration;
using Compendium.Adapters.ZeroEntropy.Http.Models;

namespace Compendium.Adapters.ZeroEntropy.Http;

/// <summary>
/// HTTP client for ZeroEntropy's <c>/models/rerank</c>: the Bearer key, ZeroEntropy's error body (<c>{detail}</c>, a
/// string or a list of <c>{loc, msg, type}</c>), and every failure of the exchange as a typed error: 401 or 403
/// <c>AI.InvalidApiKey</c>, 402 <c>AI.InsufficientCredits</c>, 429 <c>AI.RateLimitExceeded</c> (with its
/// <c>Retry-After</c>), 413 <c>AI.RequestTooLarge</c>, anything else <c>AI.RerankFailed</c>.
/// </summary>
internal sealed class ZeroEntropyHttpClient
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    private readonly HttpClient _httpClient;
    private readonly ZeroEntropyRerankerOptions _options;
    private readonly ILogger<ZeroEntropyHttpClient> _logger;

    public ZeroEntropyHttpClient(HttpClient httpClient, IOptions<ZeroEntropyRerankerOptions> options, ILogger<ZeroEntropyHttpClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        // Without validation: a malformed key fails the request, not the constructor with the key in its message.
        if (!string.IsNullOrWhiteSpace(_options.ApiKey) && !_httpClient.DefaultRequestHeaders.Contains("Authorization"))
        {
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {_options.ApiKey.Trim()}");
        }
    }

    /// <summary><c>{BaseUrl}/models/rerank</c>.</summary>
    internal Uri RerankUrl => new($"{_options.BaseUrl.TrimEnd('/')}/models/rerank");

    /// <summary>
    /// Sends one batch. A non-2xx answer is its typed error (<see cref="Describe(HttpResponseMessage, string)"/>), an
    /// unreadable body or a transport error <c>AI.RerankFailed</c>; a cancelled <paramref name="cancellationToken"/>
    /// throws, for the caller to tell its own cancellation from its deadline.
    /// </summary>
    public async Task<Result<ZeroEntropyRerankResponse>> RerankAsync(ZeroEntropyRerankRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var json = JsonSerializer.Serialize(request, JsonOptions);
            if (_options.EnableLogging)
            {
                // Never the body: the query and the documents are the caller's data.
                _logger.LogDebug(
                    "ZeroEntropy rerank request to {Url}: {Model}, {Count} documents, {Bytes} bytes",
                    RerankUrl,
                    request.Model,
                    request.Documents.Count,
                    Encoding.UTF8.GetByteCount(json));
            }

            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync(RerankUrl, content, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return Result.Failure<ZeroEntropyRerankResponse>(Describe(response, body));
            }

            var answer = JsonSerializer.Deserialize<ZeroEntropyRerankResponse>(body, JsonOptions);
            return answer is { Results: not null }
                ? Result.Success(answer)
                : Result.Failure<ZeroEntropyRerankResponse>(AIErrors.RerankFailed("ZeroEntropy answered without results"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "ZeroEntropy rerank request timed out");
            return Result.Failure<ZeroEntropyRerankResponse>(AIErrors.RerankFailed("the ZeroEntropy request timed out"));
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "HTTP error talking to ZeroEntropy");
            return Result.Failure<ZeroEntropyRerankResponse>(AIErrors.RerankFailed($"HTTP error talking to ZeroEntropy: {ex.Message}"));
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Unreadable ZeroEntropy rerank response");
            return Result.Failure<ZeroEntropyRerankResponse>(AIErrors.RerankFailed("ZeroEntropy answered with an unreadable body"));
        }
    }

    /// <summary>
    /// The typed error of a non-2xx answer, its message ending with the status and ZeroEntropy's <c>detail</c>: the key
    /// refused (401, 403), no credits left (402), the rate limit (429), a request too large (413), or
    /// <c>AI.RerankFailed</c>.
    /// </summary>
    private static Error Describe(HttpResponseMessage response, string body)
    {
        var described = DescribeError(response, body);
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => Typed(AIErrors.InvalidApiKey(), described),
            HttpStatusCode.PaymentRequired => Typed(AIErrors.InsufficientCredits(), described),
            HttpStatusCode.TooManyRequests => Typed(AIErrors.RateLimitExceeded(RetryAfter(response)), described),
            HttpStatusCode.RequestEntityTooLarge => AIErrors.RequestTooLarge(described),
            _ => AIErrors.RerankFailed(described),
        };
    }

    /// <summary><paramref name="error"/>, its message followed by what ZeroEntropy said.</summary>
    private static Error Typed(Error error, string described) =>
        new(error.Code, $"{error.Message} {described}", error.Type, error.Metadata);

    /// <summary>The <c>Retry-After</c> of a 429, as a delay or a date; <see langword="null"/> when absent.</summary>
    private static TimeSpan? RetryAfter(HttpResponseMessage response) => response.Headers.RetryAfter switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } when date > DateTimeOffset.UtcNow => date - DateTimeOffset.UtcNow,
        _ => null,
    };

    private static string DescribeError(HttpResponseMessage response, string body)
    {
        var status = $"ZeroEntropy answered {(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd();
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("detail", out var detail))
            {
                var described = detail.ValueKind switch
                {
                    JsonValueKind.String => detail.GetString(),

                    // A validation error: [{loc, msg, type}], each as "loc.path: msg".
                    JsonValueKind.Array => string.Join("; ", detail.EnumerateArray().Select(Describe)),
                    _ => null,
                };
                if (described is { Length: > 0 })
                {
                    return $"{status}: {described}";
                }
            }
        }
        catch (JsonException)
        {
            // Not ZeroEntropy's error body (a proxy's page, say): the status alone.
        }

        return status;
    }

    private static string Describe(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object)
        {
            return error.ToString();
        }

        var message = error.TryGetProperty("msg", out var msg) ? msg.ToString() : error.ToString();
        return error.TryGetProperty("loc", out var loc) && loc.ValueKind == JsonValueKind.Array
            ? $"{string.Join('.', loc.EnumerateArray().Select(l => l.ToString()))}: {message}"
            : message;
    }
}
