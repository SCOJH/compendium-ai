// -----------------------------------------------------------------------
// <copyright file="CentroidTrainer.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Configuration;

namespace Compendium.Adapters.Classification.Centroids;

/// <summary>
/// A message of the labeled corpus the centroids are learned on.
/// </summary>
public sealed record LabeledRequest
{
    /// <summary>Gets the message, as the classifier will see it.</summary>
    public required string Message { get; init; }

    /// <summary>Gets its complexity class.</summary>
    public required RequestComplexity Complexity { get; init; }

    /// <summary>Gets its needs. Empty by default.</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];
}

/// <summary>
/// Learns a <see cref="CentroidModel"/> from a labeled corpus: each class's centroid is the normalized mean of its
/// examples' normalized embeddings, and each need gets the centroid of the examples that have it and of those that do not.
/// </summary>
public static class CentroidTrainer
{
    /// <summary>The messages embedded in one request by <see cref="TrainAsync"/> by default.</summary>
    public const int DefaultBatchSize = 64;

    /// <summary>
    /// Embeds <paramref name="examples"/> with <paramref name="embedder"/> and learns the centroids. The messages are cut
    /// to <paramref name="maxInputCharacters"/> as the classifier cuts them: keep the two the same.
    /// </summary>
    /// <param name="embedder">The provider of the embedding model.</param>
    /// <param name="embeddingModel">The embedding model, the one the classifier will use.</param>
    /// <param name="examples">The labeled corpus: at least one example per class.</param>
    /// <param name="maxInputCharacters">The longest message embedded, in characters.</param>
    /// <param name="batchSize">The messages embedded in one request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The model, the provider's error, or <see cref="AIErrors.InvalidRequest"/> for a corpus that cannot train one.</returns>
    public static async Task<Result<CentroidModel>> TrainAsync(
        IAIProvider embedder,
        string embeddingModel,
        IReadOnlyList<LabeledRequest> examples,
        int maxInputCharacters = EmbeddingRequestClassifierOptions.DefaultMaxInputCharacters,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(embedder);
        ArgumentNullException.ThrowIfNull(examples);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxInputCharacters, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        var vectors = new List<float[]>(examples.Count);
        foreach (var batch in examples.Chunk(batchSize))
        {
            var response = await embedder.EmbedAsync(
                new EmbeddingRequest
                {
                    Model = embeddingModel,
                    Inputs = batch.Select(e => MessageText.Truncate(e.Message, maxInputCharacters)).ToArray(),
                },
                cancellationToken).ConfigureAwait(false);
            if (response.IsFailure)
            {
                return Result.Failure<CentroidModel>(response.Error);
            }

            var ordered = response.Value.Embeddings.OrderBy(e => e.Index).ToList();
            if (ordered.Count != batch.Length || ordered.Where((e, i) => e.Index != i).Any())
            {
                return Result.Failure<CentroidModel>(AIErrors.ClassificationFailed(
                    $"the embedder answered {ordered.Count} embeddings for {batch.Length} messages"));
            }

            vectors.AddRange(ordered.Select(e => e.Vector));
        }

        return Train(embeddingModel, examples, vectors);
    }

    /// <summary>
    /// Learns the centroids from embeddings already computed, <paramref name="vectors"/>[i] being the embedding of
    /// <paramref name="examples"/>[i].
    /// </summary>
    /// <param name="embeddingModel">The embedding model the vectors come from.</param>
    /// <param name="examples">The labeled corpus: at least one example per class.</param>
    /// <param name="vectors">One embedding per example, all of the same length.</param>
    /// <returns>The model, or <see cref="AIErrors.InvalidRequest"/> for a corpus that cannot train one.</returns>
    public static Result<CentroidModel> Train(
        string embeddingModel,
        IReadOnlyList<LabeledRequest> examples,
        IReadOnlyList<float[]> vectors)
    {
        ArgumentNullException.ThrowIfNull(examples);
        ArgumentNullException.ThrowIfNull(vectors);

        if (examples.Count == 0 || vectors.Count != examples.Count)
        {
            return Invalid($"{examples.Count} examples and {vectors.Count} embeddings");
        }

        var dimensions = vectors[0]?.Length ?? 0;
        if (vectors.Any(v => !VectorMath.IsUsable(v, dimensions)))
        {
            return Invalid($"an embedding is not {dimensions} finite values, not all zero");
        }

        var complexity = new List<ComplexityCentroid>();
        foreach (var label in Enum.GetValues<RequestComplexity>())
        {
            var members = Select(examples, vectors, e => e.Complexity == label);
            if (members.Count == 0)
            {
                return Invalid($"no example of class {label}");
            }

            complexity.Add(new ComplexityCentroid
            {
                Complexity = label,
                Vector = VectorMath.Centroid(members, dimensions),
                Examples = members.Count,
            });
        }

        var needs = new List<NeedCentroids>();
        foreach (var need in examples.SelectMany(e => e.Needs).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var present = Select(examples, vectors, e => e.Needs.Contains(need, StringComparer.Ordinal));
            var absent = Select(examples, vectors, e => !e.Needs.Contains(need, StringComparer.Ordinal));
            if (absent.Count == 0)
            {
                return Invalid($"every example has the need '{need}'");
            }

            needs.Add(new NeedCentroids
            {
                Need = need,
                Present = VectorMath.Centroid(present, dimensions),
                Absent = VectorMath.Centroid(absent, dimensions),
                Examples = present.Count,
            });
        }

        return new CentroidModel
        {
            EmbeddingModel = embeddingModel,
            Dimensions = dimensions,
            Complexity = complexity,
            Needs = needs,
        }.Validate();
    }

    private static List<float[]> Select(
        IReadOnlyList<LabeledRequest> examples,
        IReadOnlyList<float[]> vectors,
        Func<LabeledRequest, bool> predicate) =>
        examples.Select((example, i) => (example, i)).Where(p => predicate(p.example)).Select(p => vectors[p.i]).ToList();

    private static Result<CentroidModel> Invalid(string reason) =>
        Result.Failure<CentroidModel>(AIErrors.InvalidRequest($"The corpus cannot train centroids: {reason}."));
}
