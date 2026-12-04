// -----------------------------------------------------------------------
// <copyright file="MistralOcrOptions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Mistral.Configuration;

/// <summary>
/// Configuration of the <see cref="IDocumentTextRecognizer"/> over Mistral's OCR API (<c>POST /v1/ocr</c>).
/// </summary>
/// <remarks>
/// Apart from <see cref="MistralOptions"/>: the OCR is registered on its own (<c>AddCompendiumMistralOcr</c>), with its own
/// timeout, and may use another key.
/// </remarks>
public sealed class MistralOcrOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "MistralOcr";

    /// <summary>Mistral's API (<see cref="BaseUrl"/>).</summary>
    public const string DefaultBaseUrl = "https://api.mistral.ai";

    /// <summary>The model used when the call names none (<see cref="Model"/>).</summary>
    public const string DefaultModel = "mistral-ocr-latest";

    /// <summary>The largest document Mistral's OCR takes: 50 MB.</summary>
    public const long MaxDocumentBytesPerRequest = 50L * 1024 * 1024;

    /// <summary>
    /// The API's base URL, an absolute <c>http</c> or <c>https</c> URL; <c>/v1/ocr</c> is appended (<c>/ocr</c> when it
    /// already ends in <c>/v1</c>). Default <see cref="DefaultBaseUrl"/>.
    /// </summary>
    public string BaseUrl { get; set; } = DefaultBaseUrl;

    /// <summary>The API key, sent as <c>Authorization: Bearer &lt;key&gt;</c>. Required; never logged.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// The model (<c>model</c>) when <see cref="DocumentRecognitionRequest.Model"/> is unset. Default
    /// <see cref="DefaultModel"/>.
    /// </summary>
    public string Model { get; set; } = DefaultModel;

    /// <summary>
    /// The largest document sent, in bytes, at most <see cref="MaxDocumentBytesPerRequest"/>; a larger one fails the call
    /// before any request. Default <see cref="MaxDocumentBytesPerRequest"/>.
    /// </summary>
    public long MaxDocumentBytes { get; set; } = MaxDocumentBytesPerRequest;

    /// <summary>
    /// The time one request may take, in seconds; past it, the call ends with <c>AI.Timeout</c>. A long scanned document
    /// takes a while. Default 300.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Whether the options can serve a request: an absolute <c>http</c> / <c>https</c> base URL, a key, a model,
    /// <see cref="MaxDocumentBytes"/> between 1 and <see cref="MaxDocumentBytesPerRequest"/>, and
    /// <see cref="TimeoutSeconds"/> of at least 1. Checked when the recognizer is resolved (<c>AddCompendiumMistralOcr</c>
    /// validates on start) and again before each call.
    /// </summary>
    public bool IsValid() => Problem() is null;

    /// <summary>What makes the options unable to serve a request, or <see langword="null"/>. Never the key.</summary>
    internal string? Problem()
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            return $"BaseUrl must be an absolute http or https URL, not '{BaseUrl}'";
        }

        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            return "ApiKey is required";
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            return "Model is required";
        }

        if (MaxDocumentBytes is < 1 or > MaxDocumentBytesPerRequest)
        {
            return $"MaxDocumentBytes must be between 1 and {MaxDocumentBytesPerRequest}, not {MaxDocumentBytes}";
        }

        return TimeoutSeconds < 1 ? $"TimeoutSeconds must be at least 1, not {TimeoutSeconds}" : null;
    }

    /// <summary>The message <c>AddCompendiumMistralOcr</c> fails the start with when <see cref="IsValid"/> is false.</summary>
    internal const string InvalidMessage =
        "MistralOcrOptions: BaseUrl must be an absolute http or https URL, ApiKey and Model are required, MaxDocumentBytes between 1 and 52428800, and TimeoutSeconds at least 1.";
}
