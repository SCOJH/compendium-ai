// -----------------------------------------------------------------------
// <copyright file="MistralOcrModels.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Mistral.Http.Models;

/// <summary>
/// Mistral OCR request body (<c>POST /v1/ocr</c>). Tables stay in each page's Markdown: no <c>table_format</c> is sent.
/// </summary>
internal sealed class MistralOcrRequest
{
    [JsonPropertyName("model")]
    public required string Model { get; set; }

    [JsonPropertyName("document")]
    public required MistralOcrDocument Document { get; set; }

    [JsonPropertyName("pages")]
    public List<int>? Pages { get; set; }

    // The images found on the pages are not sent back: only their place in the Markdown.
    [JsonPropertyName("include_image_base64")]
    public bool IncludeImageBase64 { get; set; }
}

/// <summary>
/// The document, as a data URL: <c>document_url</c> for a PDF or an office document, <c>image_url</c> for an image.
/// </summary>
internal sealed class MistralOcrDocument
{
    [JsonPropertyName("type")]
    public required string Type { get; set; }

    [JsonPropertyName("document_url")]
    public string? DocumentUrl { get; set; }

    [JsonPropertyName("image_url")]
    public string? ImageUrl { get; set; }
}

internal sealed class MistralOcrResponse
{
    [JsonPropertyName("pages")]
    public List<MistralOcrPage>? Pages { get; set; }

    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("usage_info")]
    public MistralOcrUsage? UsageInfo { get; set; }
}

internal sealed class MistralOcrPage
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("markdown")]
    public string? Markdown { get; set; }
}

internal sealed class MistralOcrUsage
{
    [JsonPropertyName("pages_processed")]
    public int PagesProcessed { get; set; }

    [JsonPropertyName("doc_size_bytes")]
    public long? DocSizeBytes { get; set; }
}
