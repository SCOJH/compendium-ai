// -----------------------------------------------------------------------
// <copyright file="IDocumentTextRecognizer.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Abstractions.AI.Models;

namespace Compendium.Abstractions.AI;

/// <summary>
/// Recognizes the text of a document's pages (optical character recognition): a scanned PDF or an image in, the text of
/// each page out, as Markdown, tables included. Implementations delegate to providers such as Mistral OCR. This port is
/// consumed by document ingestion when a file carries no text layer.
/// </summary>
public interface IDocumentTextRecognizer
{
    /// <summary>
    /// Recognizes the text of the requested pages of a document.
    /// </summary>
    /// <param name="request">The document, its media type, and the pages to read (every page when unset).</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// A result containing one <see cref="RecognizedPage"/> per page read, in page order, and the usage in pages, or an
    /// error.
    /// </returns>
    Task<Result<RecognizedDocument>> RecognizeAsync(DocumentRecognitionRequest request, CancellationToken ct);
}
