// -----------------------------------------------------------------------
// <copyright file="EmbeddingRequestClassifierOptions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Classification.Configuration;

/// <summary>
/// Configuration of the <see cref="Services.EmbeddingRequestClassifier"/>.
/// </summary>
public sealed class EmbeddingRequestClassifierOptions
{
    /// <summary>The longest message embedded by default: 2 048 characters, about 512 tokens.</summary>
    public const int DefaultMaxInputCharacters = 2048;

    /// <summary>The softmax temperature by default (<see cref="Temperature"/>).</summary>
    public const double DefaultTemperature = 0.05;

    /// <summary>
    /// The longest message embedded, in characters; a longer one is cut. Default <see cref="DefaultMaxInputCharacters"/>.
    /// Train the centroids with the same value.
    /// </summary>
    public int MaxInputCharacters { get; set; } = DefaultMaxInputCharacters;

    /// <summary>
    /// The temperature of the softmax over the classes' cosine similarities that gives the confidence: the lower, the
    /// faster a margin turns into confidence. Above 0. Default <see cref="DefaultTemperature"/>.
    /// </summary>
    public double Temperature { get; set; } = DefaultTemperature;

    /// <summary>Whether the values are usable.</summary>
    internal bool IsValid() => MaxInputCharacters >= 1 && double.IsFinite(Temperature) && Temperature > 0;
}
