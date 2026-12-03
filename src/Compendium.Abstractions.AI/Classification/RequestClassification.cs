// -----------------------------------------------------------------------
// <copyright file="RequestClassification.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Classification;

/// <summary>
/// The complexity class of a request.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RequestComplexity
{
    /// <summary>A short, direct request a small model answers as well as a large one.</summary>
    Simple,

    /// <summary>An ordinary request: some reasoning, writing or a tool call.</summary>
    Standard,

    /// <summary>A request that needs a strong model: multi-step reasoning, long analysis, planning.</summary>
    Complex,
}

/// <summary>
/// Which kind of classifier produced a <see cref="RequestClassification"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClassificationStage
{
    /// <summary>Nearest centroids on the message's embedding.</summary>
    Embeddings,

    /// <summary>A chat model asked for a structured answer.</summary>
    Model,
}

/// <summary>
/// The classification of a request by an <see cref="IRequestClassifier"/>.
/// </summary>
public sealed record RequestClassification
{
    /// <summary>
    /// Gets the complexity class.
    /// </summary>
    public required RequestComplexity Complexity { get; init; }

    /// <summary>
    /// Gets the confidence in <see cref="Complexity"/>, from 0 to 1. The caller compares it with its own threshold.
    /// </summary>
    public required double Confidence { get; init; }

    /// <summary>
    /// Gets the margin between the two closest classes (difference of their cosine similarities), or
    /// <see langword="null"/> when the classifier has none (a model's answer).
    /// </summary>
    public double? Margin { get; init; }

    /// <summary>
    /// Gets the needs detected in the request (for instance <c>code</c>, <c>web_search</c>), from the classifier's own
    /// vocabulary, in that vocabulary's order. Empty when none is detected.
    /// </summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    /// <summary>
    /// Gets which kind of classifier produced this classification.
    /// </summary>
    public required ClassificationStage Stage { get; init; }

    /// <summary>
    /// Gets the provider of the chat model that answered, or <see langword="null"/> when no chat model was called.
    /// </summary>
    public string? Provider { get; init; }

    /// <summary>
    /// Gets the chat model that answered, or <see langword="null"/> when no chat model was called.
    /// </summary>
    public string? Model { get; init; }
}
