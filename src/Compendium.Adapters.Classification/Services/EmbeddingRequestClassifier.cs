// -----------------------------------------------------------------------
// <copyright file="EmbeddingRequestClassifier.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Centroids;
using Compendium.Adapters.Classification.Configuration;

namespace Compendium.Adapters.Classification.Services;

/// <summary>
/// An <see cref="IRequestClassifier"/> by nearest centroids: the message, cut to
/// <see cref="EmbeddingRequestClassifierOptions.MaxInputCharacters"/>, is embedded once by the centroids' embedding model,
/// and the closest class centroid (cosine) gives the class. One embedding call, no chat model.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="RequestClassification.Margin"/> is the difference between the two highest similarities;
/// <see cref="RequestClassification.Confidence"/> is the winning class's share in a softmax of the similarities at
/// <see cref="EmbeddingRequestClassifierOptions.Temperature"/>. A need is detected when the message is closer to the
/// centroid of the examples that have it than to the centroid of those that do not.
/// </para>
/// <para>
/// The context (<see cref="ClassificationRequest.Context"/>) is not read: the centroids are learned on messages alone.
/// </para>
/// </remarks>
public sealed class EmbeddingRequestClassifier : IRequestClassifier
{
    private readonly IAIProvider _embedder;
    private readonly CentroidModel _centroids;
    private readonly EmbeddingRequestClassifierOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="EmbeddingRequestClassifier"/> class.
    /// </summary>
    /// <param name="embedder">The provider of <see cref="CentroidModel.EmbeddingModel"/>.</param>
    /// <param name="centroids">The centroids; an invalid model (<see cref="CentroidModel.Validate"/>) is refused.</param>
    /// <param name="options">The settings, or <see langword="null"/> for the defaults.</param>
    public EmbeddingRequestClassifier(
        IAIProvider embedder,
        CentroidModel centroids,
        EmbeddingRequestClassifierOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(embedder);
        ArgumentNullException.ThrowIfNull(centroids);

        var valid = centroids.Validate();
        if (valid.IsFailure)
        {
            throw new ArgumentException(valid.Error.Message, nameof(centroids));
        }

        _options = options ?? new EmbeddingRequestClassifierOptions();
        if (!_options.IsValid())
        {
            throw new ArgumentException(
                "MaxInputCharacters must be at least 1 and Temperature above 0.", nameof(options));
        }

        _embedder = embedder;
        _centroids = centroids;
    }

    /// <inheritdoc />
    public async Task<Result<RequestClassification>> ClassifyAsync(
        ClassificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return Result.Failure<RequestClassification>(AIErrors.InvalidRequest("The message to classify is empty."));
        }

        var response = await _embedder.EmbedAsync(
            new EmbeddingRequest
            {
                Model = _centroids.EmbeddingModel,
                Inputs = [MessageText.Truncate(request.Message, _options.MaxInputCharacters)],
                TenantId = request.TenantId,
                UserId = request.UserId,
            },
            cancellationToken).ConfigureAwait(false);
        if (response.IsFailure)
        {
            return Result.Failure<RequestClassification>(response.Error);
        }

        if (response.Value.Embeddings is not [{ Vector: var vector }] ||
            !VectorMath.IsUsable(vector, _centroids.Dimensions))
        {
            return Result.Failure<RequestClassification>(AIErrors.ClassificationFailed(
                $"the embedder did not answer one embedding of {_centroids.Dimensions} finite values"));
        }

        var ranked = _centroids.Complexity
            .Select(c => (c.Complexity, Similarity: VectorMath.Cosine(vector, c.Vector)))
            .OrderByDescending(c => c.Similarity)
            .ToList();
        var best = ranked[0];
        var softmax = ranked.Sum(c => Math.Exp((c.Similarity - best.Similarity) / _options.Temperature));

        return Result.Success(new RequestClassification
        {
            Complexity = best.Complexity,
            Confidence = 1 / softmax,
            Margin = best.Similarity - ranked[1].Similarity,
            Needs = _centroids.Needs
                .Where(n => VectorMath.Cosine(vector, n.Present) > VectorMath.Cosine(vector, n.Absent))
                .Select(n => n.Need)
                .ToList(),
            Stage = ClassificationStage.Embeddings,
        });
    }
}
