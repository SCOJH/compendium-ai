// -----------------------------------------------------------------------
// <copyright file="DocumentRecognitionRequest.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents a document whose pages' text is to be recognized.
/// </summary>
public sealed record DocumentRecognitionRequest
{
    /// <summary>
    /// Gets the document's bytes (a PDF, an image…). Never logged.
    /// </summary>
    public required ReadOnlyMemory<byte> Content { get; init; }

    /// <summary>
    /// Gets the document's media type, such as <c>application/pdf</c> or <c>image/png</c>.
    /// </summary>
    public required string MediaType { get; init; }

    /// <summary>
    /// Gets the zero-based indices of the pages to read; every page of the document when unset.
    /// </summary>
    public IReadOnlyList<int>? Pages { get; init; }

    /// <summary>
    /// Gets the optional model identifier to use for the recognition.
    /// </summary>
    public string? Model { get; init; }
}
