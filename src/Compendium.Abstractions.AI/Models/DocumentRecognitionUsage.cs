// -----------------------------------------------------------------------
// <copyright file="DocumentRecognitionUsage.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents what a document recognition used: providers bill it by the page.
/// </summary>
public sealed record DocumentRecognitionUsage
{
    /// <summary>
    /// Gets the number of pages processed.
    /// </summary>
    public required int Pages { get; init; }

    /// <summary>
    /// Gets the size of the document the provider processed, in bytes, when it says.
    /// </summary>
    public long? DocumentBytes { get; init; }
}
