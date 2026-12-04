// -----------------------------------------------------------------------
// <copyright file="RecognizedDocument.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents the text recognized in a document, page by page.
/// </summary>
public sealed record RecognizedDocument
{
    /// <summary>
    /// Gets the pages read, by ascending <see cref="RecognizedPage.Index"/>.
    /// </summary>
    public required IReadOnlyList<RecognizedPage> Pages { get; init; }

    /// <summary>
    /// Gets what the recognition used, in pages.
    /// </summary>
    public required DocumentRecognitionUsage Usage { get; init; }

    /// <summary>
    /// Gets the model that read the document, as the provider names it, when it says.
    /// </summary>
    public string? Model { get; init; }
}
