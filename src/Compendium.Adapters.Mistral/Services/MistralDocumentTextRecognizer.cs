// -----------------------------------------------------------------------
// <copyright file="MistralDocumentTextRecognizer.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Mistral.Configuration;
using Compendium.Adapters.Mistral.Http;
using Compendium.Adapters.Mistral.Http.Models;

namespace Compendium.Adapters.Mistral.Services;

/// <summary>
/// <see cref="IDocumentTextRecognizer"/> over Mistral's OCR API (<c>POST /v1/ocr</c>): the document goes as a base64 data
/// URL, and each page comes back as Markdown, its tables as Markdown tables, with the pages Mistral processed.
/// </summary>
/// <remarks>
/// <para>
/// A PDF or an office document (<c>.docx</c>, <c>.pptx</c>) goes as <c>document_url</c>, an image (<c>image/*</c>) as
/// <c>image_url</c>; any other media type is <c>AI.InvalidRequest</c>, and so are an empty document, one larger than
/// <see cref="MistralOcrOptions.MaxDocumentBytes"/>, and a negative or repeated page index. The images found on the pages
/// are not sent back (<c>include_image_base64: false</c>).
/// </para>
/// <para>
/// The answer is checked: at least one page, each index once, and exactly the pages asked when
/// <see cref="DocumentRecognitionRequest.Pages"/> is set; otherwise <c>AI.DocumentRecognitionFailed</c>. The usage is
/// Mistral's <c>pages_processed</c>, or the pages read when Mistral does not say.
/// </para>
/// <para>
/// Every failure is a <see cref="Result"/>, never an exception (see <see cref="MistralOcrHttpClient.OcrAsync"/> for the
/// errors of the exchange); only the caller's own cancellation throws. The document's bytes and its text are never
/// logged.
/// </para>
/// </remarks>
internal sealed class MistralDocumentTextRecognizer : IDocumentTextRecognizer
{
    private static readonly HashSet<string> DocumentMediaTypes = new(StringComparer.Ordinal)
    {
        "application/pdf",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    };

    private readonly MistralOcrHttpClient _httpClient;
    private readonly MistralOcrOptions _options;
    private readonly ILogger<MistralDocumentTextRecognizer> _logger;

    public MistralDocumentTextRecognizer(
        MistralOcrHttpClient httpClient,
        IOptions<MistralOcrOptions> options,
        ILogger<MistralDocumentTextRecognizer> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<RecognizedDocument>> RecognizeAsync(DocumentRecognitionRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Invalid(request) is { } invalid)
        {
            return Result.Failure<RecognizedDocument>(AIErrors.InvalidRequest(invalid));
        }

        if (_options.Problem() is { } problem)
        {
            return Result.Failure<RecognizedDocument>(
                AIErrors.DocumentRecognitionFailed($"the Mistral OCR is misconfigured: {problem}"));
        }

        var mediaType = MediaType(request.MediaType);
        var model = string.IsNullOrWhiteSpace(request.Model) ? _options.Model : request.Model;
        _logger.LogDebug(
            "Recognizing the text of a {Bytes}-byte {MediaType} document with Mistral {Model}, {Pages} pages asked",
            request.Content.Length,
            mediaType,
            model,
            request.Pages?.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "all");

        var answer = await _httpClient.OcrAsync(Request(request, mediaType, model), ct);
        if (answer.IsFailure)
        {
            return Result.Failure<RecognizedDocument>(answer.Error);
        }

        var read = Read(answer.Value, request.Pages);
        if (read.IsSuccess)
        {
            _logger.LogDebug(
                "Mistral read {Pages} pages, {Processed} processed",
                read.Value.Pages.Count,
                read.Value.Usage.Pages);
        }

        return read;
    }

    private string? Invalid(DocumentRecognitionRequest request)
    {
        if (request.Content.IsEmpty)
        {
            return "The document is empty.";
        }

        if (request.Content.Length > _options.MaxDocumentBytes)
        {
            return $"The document is {request.Content.Length} bytes, more than the {_options.MaxDocumentBytes} Mistral's OCR is set to take.";
        }

        var mediaType = MediaType(request.MediaType);
        if (!DocumentMediaTypes.Contains(mediaType) && !mediaType.StartsWith("image/", StringComparison.Ordinal))
        {
            return $"Mistral's OCR reads PDF, DOCX, PPTX and images, not '{mediaType}'.";
        }

        if (request.Pages is { } pages)
        {
            if (pages.Count == 0)
            {
                return "No page asked: leave Pages unset to read every page.";
            }

            if (pages.Any(p => p < 0))
            {
                return "A page index is negative.";
            }

            if (pages.Distinct().Count() != pages.Count)
            {
                return "A page is asked twice.";
            }
        }

        return null;
    }

    // "Application/PDF; name=a.pdf" → "application/pdf".
    private static string MediaType(string? mediaType) =>
        (mediaType ?? string.Empty).Split(';', 2)[0].Trim().ToLowerInvariant();

    private static MistralOcrRequest Request(DocumentRecognitionRequest request, string mediaType, string model)
    {
        var dataUrl = $"data:{mediaType};base64,{Convert.ToBase64String(request.Content.Span)}";
        var document = DocumentMediaTypes.Contains(mediaType)
            ? new MistralOcrDocument { Type = "document_url", DocumentUrl = dataUrl }
            : new MistralOcrDocument { Type = "image_url", ImageUrl = dataUrl };

        return new MistralOcrRequest
        {
            Model = model,
            Document = document,
            Pages = request.Pages?.ToList(),
            IncludeImageBase64 = false,
        };
    }

    private static Result<RecognizedDocument> Read(MistralOcrResponse answer, IReadOnlyList<int>? asked)
    {
        if (answer.Pages is not { Count: > 0 } pages)
        {
            return Result.Failure<RecognizedDocument>(AIErrors.DocumentRecognitionFailed("Mistral answered without pages"));
        }

        var seen = new HashSet<int>();
        foreach (var page in pages)
        {
            if (page.Index < 0 || !seen.Add(page.Index))
            {
                return Result.Failure<RecognizedDocument>(
                    AIErrors.DocumentRecognitionFailed($"Mistral answered page {page.Index} twice or out of the document"));
            }
        }

        if (asked is not null && !seen.SetEquals(asked))
        {
            return Result.Failure<RecognizedDocument>(AIErrors.DocumentRecognitionFailed(
                $"Mistral answered pages {string.Join(", ", seen.Order())} for pages {string.Join(", ", asked.Order())} asked"));
        }

        var recognized = pages
            .OrderBy(p => p.Index)
            .Select(p => new RecognizedPage { Index = p.Index, Markdown = p.Markdown ?? string.Empty })
            .ToList();

        return Result.Success(new RecognizedDocument
        {
            Pages = recognized,
            Usage = new DocumentRecognitionUsage
            {
                Pages = answer.UsageInfo is { PagesProcessed: > 0 } usage ? usage.PagesProcessed : recognized.Count,
                DocumentBytes = answer.UsageInfo?.DocSizeBytes,
            },
            Model = answer.Model,
        });
    }
}
