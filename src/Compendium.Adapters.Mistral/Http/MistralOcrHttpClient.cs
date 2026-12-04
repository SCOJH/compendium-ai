// -----------------------------------------------------------------------
// <copyright file="MistralOcrHttpClient.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Text;
using Compendium.Adapters.Mistral.Configuration;
using Compendium.Adapters.Mistral.Http.Models;

namespace Compendium.Adapters.Mistral.Http;

/// <summary>
/// HTTP client for Mistral's <c>/v1/ocr</c>: the Bearer key, Mistral's error bodies, and every failure of the exchange
/// as a typed <see cref="Error"/>.
/// </summary>
/// <remarks>
/// Neither the request body (the document, in base64) nor the response body (the document's text) is ever logged, and
/// an error never carries a body Mistral sent back as is: a 422 echoes the input it refused.
/// </remarks>
internal sealed class MistralOcrHttpClient
{
    private const int MaxErrorMessageLength = 300;

    private readonly HttpClient _httpClient;
    private readonly MistralOcrOptions _options;
    private readonly ILogger<MistralOcrHttpClient> _logger;

    public MistralOcrHttpClient(HttpClient httpClient, IOptions<MistralOcrOptions> options, ILogger<MistralOcrHttpClient> logger)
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

    /// <summary><c>{BaseUrl}/v1/ocr</c>, or <c>{BaseUrl}/ocr</c> when the base URL already ends in <c>/v1</c>.</summary>
    internal Uri OcrUrl
    {
        get
        {
            var baseUrl = _options.BaseUrl.TrimEnd('/');
            return new Uri(baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? $"{baseUrl}/ocr" : $"{baseUrl}/v1/ocr");
        }
    }

    /// <summary>
    /// Sends one OCR request. 401 is <c>AI.InvalidApiKey</c>, 402 <c>AI.InsufficientCredits</c>, 429
    /// <c>AI.RateLimitExceeded</c> (with its <c>Retry-After</c>), 404 <c>AI.ModelNotFound</c>, a timeout
    /// <c>AI.Timeout</c>; any other non-2xx answer, an unreadable body or a transport error is
    /// <c>AI.DocumentRecognitionFailed</c>. A cancelled <paramref name="cancellationToken"/> throws.
    /// </summary>
    public async Task<Result<MistralOcrResponse>> OcrAsync(MistralOcrRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var json = JsonSerializer.Serialize(request, MistralHttpClient.JsonOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync(OcrUrl, content, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var error = ToError(response, body, request.Model);
                _logger.LogWarning("Mistral OCR answered {StatusCode}: {Code}", (int)response.StatusCode, error.Code);
                return Result.Failure<MistralOcrResponse>(error);
            }

            var answer = JsonSerializer.Deserialize<MistralOcrResponse>(body, MistralHttpClient.JsonOptions);
            return answer is not null
                ? Result.Success(answer)
                : Result.Failure<MistralOcrResponse>(AIErrors.DocumentRecognitionFailed("Mistral answered with an empty body"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "Mistral OCR request timed out");
            return Result.Failure<MistralOcrResponse>(AIErrors.Timeout(TimeSpan.FromSeconds(_options.TimeoutSeconds)));
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "HTTP error talking to Mistral OCR");
            return Result.Failure<MistralOcrResponse>(
                AIErrors.DocumentRecognitionFailed($"HTTP error talking to Mistral: {ex.Message}"));
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Unreadable Mistral OCR response");
            return Result.Failure<MistralOcrResponse>(
                AIErrors.DocumentRecognitionFailed("Mistral answered with an unreadable body"));
        }
    }

    private static Error ToError(HttpResponseMessage response, string body, string model) => response.StatusCode switch
    {
        HttpStatusCode.Unauthorized => AIErrors.InvalidApiKey(),
        HttpStatusCode.PaymentRequired => AIErrors.InsufficientCredits(),
        HttpStatusCode.TooManyRequests => AIErrors.RateLimitExceeded(RetryAfter(response)),
        HttpStatusCode.NotFound => AIErrors.ModelNotFound(model),
        _ => AIErrors.DocumentRecognitionFailed(Describe(response, body)),
    };

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter is not { } retryAfter)
        {
            return null;
        }

        if (retryAfter.Delta is { } delta)
        {
            return delta;
        }

        return retryAfter.Date is { } date && date > DateTimeOffset.UtcNow ? date - DateTimeOffset.UtcNow : null;
    }

    /// <summary>
    /// The status, and Mistral's message when it is text: <c>{error: {message}}</c>, <c>{message: "…"}</c>,
    /// <c>{message: {detail: "…"}}</c>, or each <c>loc: msg</c> of a 422's <c>detail</c> list — never its <c>input</c>,
    /// never a body as is.
    /// </summary>
    private static string Describe(HttpResponseMessage response, string body)
    {
        var status = $"Mistral answered {(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd();
        var message = Message(body);
        if (string.IsNullOrWhiteSpace(message))
        {
            return status;
        }

        return message.Length > MaxErrorMessageLength
            ? $"{status}: {message[..MaxErrorMessageLength]}…"
            : $"{status}: {message}";
    }

    private static string? Message(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            var error = JsonSerializer.Deserialize<MistralErrorResponse>(body, MistralHttpClient.JsonOptions);
            if (error?.Error?.Message is { Length: > 0 } openAiMessage)
            {
                return openAiMessage;
            }

            if (error?.Message is not { } message)
            {
                return null;
            }

            if (message.ValueKind == JsonValueKind.String)
            {
                return message.GetString();
            }

            if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("detail", out var detail))
            {
                return null;
            }

            return detail.ValueKind switch
            {
                JsonValueKind.String => detail.GetString(),
                JsonValueKind.Array => string.Join("; ", detail.EnumerateArray().Select(Problem).OfType<string>()),
                _ => null,
            };
        }
        catch (JsonException)
        {
            // Not Mistral's error body (a proxy's page, say): the status alone.
            return null;
        }
    }

    // One item of a 422's detail list: "loc: msg", without its "input".
    private static string? Problem(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("msg", out var msg)
            || msg.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var loc = item.TryGetProperty("loc", out var path) && path.ValueKind == JsonValueKind.Array
            ? string.Join(".", path.EnumerateArray().Select(p => p.ToString()))
            : null;
        return string.IsNullOrEmpty(loc) ? msg.GetString() : $"{loc}: {msg.GetString()}";
    }
}
