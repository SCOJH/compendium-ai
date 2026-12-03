// -----------------------------------------------------------------------
// <copyright file="RequestClassifierOptions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Classification.Configuration;

/// <summary>
/// Configuration of the <see cref="IRequestClassifier"/> registered by
/// <see cref="DependencyInjection.ServiceCollectionExtensions.AddCompendiumRequestClassifier(Microsoft.Extensions.DependencyInjection.IServiceCollection, Microsoft.Extensions.Configuration.IConfiguration)"/>:
/// the embedding classifier, and the chat model it falls back to below <see cref="MarginThreshold"/> when
/// <see cref="Fallback"/> is set.
/// </summary>
public sealed class RequestClassifierOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "RequestClassifier";

    /// <summary>The margin below which the fallback is called, by default (<see cref="MarginThreshold"/>).</summary>
    public const double DefaultMarginThreshold = 0.10;

    /// <summary>
    /// The path of the centroid model's JSON (<see cref="Centroids.CentroidModel.ToJson"/>), read once at the first
    /// resolution. Required.
    /// </summary>
    public string CentroidsPath { get; set; } = string.Empty;

    /// <summary>
    /// The <see cref="IAIProvider.ProviderId"/> of the registered <see cref="IAIProvider"/> that embeds the messages (for
    /// instance <c>huggingface</c> for a Text Embeddings Inference endpoint), or <see langword="null"/> (the default) for
    /// the <see cref="IAIProvider"/> resolved without one.
    /// </summary>
    public string? EmbeddingProvider { get; set; }

    /// <summary>The embedding classifier's settings.</summary>
    public EmbeddingRequestClassifierOptions Embedding { get; set; } = new();

    /// <summary>
    /// The margin between the two closest classes below which the <see cref="Fallback"/> model is asked instead; at or
    /// above it, the embedding classification stands. From 0 to 2. Default <see cref="DefaultMarginThreshold"/>.
    /// </summary>
    public double MarginThreshold { get; set; } = DefaultMarginThreshold;

    /// <summary>
    /// The <see cref="IAIProvider.ProviderId"/> of the registered <see cref="IAIProvider"/> of the <see cref="Fallback"/>
    /// model (for instance <c>mistral</c>), or <see langword="null"/> (the default) for the <see cref="IAIProvider"/>
    /// resolved without one.
    /// </summary>
    public string? FallbackProvider { get; set; }

    /// <summary>
    /// The chat model asked below <see cref="MarginThreshold"/>, or <see langword="null"/> (the default) for none: the
    /// embedding classification then always stands.
    /// </summary>
    public ModelRequestClassifierOptions? Fallback { get; set; }

    /// <summary>The message given when the options are not valid.</summary>
    internal const string InvalidMessage =
        "RequestClassifier: CentroidsPath is required, MarginThreshold must be from 0 to 2, Embedding.MaxInputCharacters " +
        "at least 1, Embedding.Temperature above 0, and a Fallback needs a Model, a Temperature from 0 to 2, MaxTokens " +
        "at least 16, MaxContextMessages at least 0 and MaxInputCharacters at least 1.";

    /// <summary>Whether the values are usable.</summary>
    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(CentroidsPath) &&
        MarginThreshold is >= 0 and <= 2 &&
        Embedding is not null && Embedding.IsValid() &&
        (Fallback is null || Fallback.IsValid());
}
