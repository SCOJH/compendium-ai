// -----------------------------------------------------------------------
// <copyright file="RecognizedPage.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents the text recognized on one page of a document.
/// </summary>
public sealed record RecognizedPage
{
    /// <summary>
    /// Gets the zero-based index of the page in the document.
    /// </summary>
    public required int Index { get; init; }

    /// <summary>
    /// Gets the page's text as Markdown, tables included (as Markdown tables).
    /// </summary>
    public required string Markdown { get; init; }
}
