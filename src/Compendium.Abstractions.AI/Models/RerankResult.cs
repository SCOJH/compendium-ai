// -----------------------------------------------------------------------
// <copyright file="RerankResult.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents the outcome of a rerank: the documents by descending relevance, and what the provider counted for it.
/// </summary>
public sealed record RerankResult
{
    /// <summary>
    /// Gets the reranked documents, ordered by descending relevance.
    /// </summary>
    public required IReadOnlyList<RerankedDocument> Documents { get; init; }

    /// <summary>
    /// Gets the usage of the call, or <see langword="null"/> when the reranker does not report it.
    /// </summary>
    public RerankUsage? Usage { get; init; }
}
