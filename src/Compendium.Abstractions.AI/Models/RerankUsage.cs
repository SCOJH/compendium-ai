// -----------------------------------------------------------------------
// <copyright file="RerankUsage.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents what a rerank provider counted for one rerank call, summed over every request the call made.
/// </summary>
public sealed record RerankUsage
{
    /// <summary>
    /// Gets the model the documents were scored with.
    /// </summary>
    public required string Model { get; init; }

    /// <summary>
    /// Gets the number of requests sent to the provider.
    /// </summary>
    public required int Requests { get; init; }

    /// <summary>
    /// Gets the tokens the provider counted (and bills), or <see langword="null"/> when it does not report them.
    /// </summary>
    public long? Tokens { get; init; }

    /// <summary>
    /// Gets the request bytes the provider counted, or <see langword="null"/> when it does not report them.
    /// </summary>
    public long? Bytes { get; init; }
}
