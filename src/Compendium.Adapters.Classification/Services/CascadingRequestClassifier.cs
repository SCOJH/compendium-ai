// -----------------------------------------------------------------------
// <copyright file="CascadingRequestClassifier.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Configuration;

namespace Compendium.Adapters.Classification.Services;

/// <summary>
/// An <see cref="IRequestClassifier"/> in two stages: the primary classifier (by embeddings) answers alone when its
/// margin is at or above the threshold; below it, or when the primary has no margin to give, the fallback (a chat
/// model) is asked and its answer stands.
/// </summary>
/// <remarks>
/// A failure of either stage comes back as it is: the primary's error does not call the fallback, and the fallback's
/// error does not fall back to the primary's uncertain classification. The caller decides what a failure means (its
/// default model, for instance).
/// </remarks>
public sealed class CascadingRequestClassifier : IRequestClassifier
{
    private readonly IRequestClassifier _primary;
    private readonly IRequestClassifier _fallback;
    private readonly double _marginThreshold;
    private readonly ILogger<CascadingRequestClassifier>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CascadingRequestClassifier"/> class.
    /// </summary>
    /// <param name="primary">The classifier asked first.</param>
    /// <param name="fallback">The classifier asked below <paramref name="marginThreshold"/>.</param>
    /// <param name="marginThreshold">The margin below which the fallback is asked, from 0 to 2.</param>
    /// <param name="logger">The logger, or <see langword="null"/>.</param>
    public CascadingRequestClassifier(
        IRequestClassifier primary,
        IRequestClassifier fallback,
        double marginThreshold = RequestClassifierOptions.DefaultMarginThreshold,
        ILogger<CascadingRequestClassifier>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(fallback);
        if (marginThreshold is not (>= 0 and <= 2))
        {
            throw new ArgumentOutOfRangeException(nameof(marginThreshold), marginThreshold, "The margin threshold must be from 0 to 2.");
        }

        _primary = primary;
        _fallback = fallback;
        _marginThreshold = marginThreshold;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<RequestClassification>> ClassifyAsync(
        ClassificationRequest request,
        CancellationToken cancellationToken = default)
    {
        var primary = await _primary.ClassifyAsync(request, cancellationToken).ConfigureAwait(false);
        if (primary.IsFailure)
        {
            return primary;
        }

        if (primary.Value.Margin is { } margin && margin >= _marginThreshold)
        {
            return primary;
        }

        _logger?.LogDebug(
            "Request classification margin {Margin} is below {Threshold}: asking the fallback classifier.",
            primary.Value.Margin,
            _marginThreshold);
        return await _fallback.ClassifyAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
