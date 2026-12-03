// -----------------------------------------------------------------------
// <copyright file="ClassificationRequest.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Classification;

/// <summary>
/// The request given to an <see cref="IRequestClassifier"/>: the message to classify and a short context.
/// </summary>
public sealed record ClassificationRequest
{
    /// <summary>
    /// Gets the message to classify: the user's last message, as text.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Gets the short context of the message, oldest first: a few previous turns of the conversation, as text. Empty by
    /// default. An implementation may ignore it (the embedding classifier reads the message alone).
    /// </summary>
    public IReadOnlyList<string> Context { get; init; } = [];

    /// <summary>
    /// Gets the tenant ID for multi-tenant scenarios, passed on to the provider calls.
    /// </summary>
    public string? TenantId { get; init; }

    /// <summary>
    /// Gets the user ID for usage tracking, passed on to the provider calls.
    /// </summary>
    public string? UserId { get; init; }
}
