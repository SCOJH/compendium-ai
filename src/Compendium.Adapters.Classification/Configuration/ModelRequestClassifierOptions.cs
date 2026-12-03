// -----------------------------------------------------------------------
// <copyright file="ModelRequestClassifierOptions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Classification.Configuration;

/// <summary>
/// Configuration of the <see cref="Services.ModelRequestClassifier"/>: the chat model asked for a structured answer.
/// </summary>
public sealed class ModelRequestClassifierOptions
{
    /// <summary>The answer's token budget by default (<see cref="MaxTokens"/>).</summary>
    public const int DefaultMaxTokens = 64;

    /// <summary>The previous turns sent by default (<see cref="MaxContextMessages"/>).</summary>
    public const int DefaultMaxContextMessages = 4;

    /// <summary>
    /// The chat model, as in <see cref="CompletionRequest.Model"/>. Required: no model is assumed; a small, fast one
    /// fits (for instance a small Mistral model on la Plateforme).
    /// </summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>The temperature. Default 0, the same answer for the same message.</summary>
    public float Temperature { get; set; }

    /// <summary>The answer's token budget. Default <see cref="DefaultMaxTokens"/>; at least 16.</summary>
    public int MaxTokens { get; set; } = DefaultMaxTokens;

    /// <summary>
    /// The most recent turns of <see cref="ClassificationRequest.Context"/> sent with the message. Default
    /// <see cref="DefaultMaxContextMessages"/>; 0 sends none.
    /// </summary>
    public int MaxContextMessages { get; set; } = DefaultMaxContextMessages;

    /// <summary>
    /// The longest message and turn sent, in characters; a longer one is cut. Default
    /// <see cref="EmbeddingRequestClassifierOptions.DefaultMaxInputCharacters"/>.
    /// </summary>
    public int MaxInputCharacters { get; set; } = EmbeddingRequestClassifierOptions.DefaultMaxInputCharacters;

    /// <summary>Whether the values are usable.</summary>
    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(Model) &&
        Temperature is >= 0 and <= 2 &&
        MaxTokens >= 16 &&
        MaxContextMessages >= 0 &&
        MaxInputCharacters >= 1;
}
