// -----------------------------------------------------------------------
// <copyright file="IRequestClassifier.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Classification;

/// <summary>
/// Classifies an incoming request before it is answered: how complex it is, what it is likely to need, and how sure the
/// classifier is. A caller uses it to pick a model (a cheaper one for a simple request) or to narrow the tools it offers;
/// the classifier only describes the request and never decides for the caller.
/// </summary>
/// <remarks>
/// It is meant to run on every message, in front of the answer: implementations are fast (tens of milliseconds for the
/// embedding one) and every failure comes back as a <see cref="Result"/>, so the caller can fall back to its default
/// model instead of failing. A classification below the caller's own confidence threshold is the caller's to discard.
/// </remarks>
public interface IRequestClassifier
{
    /// <summary>
    /// Classifies <paramref name="request"/>.
    /// </summary>
    /// <param name="request">The message to classify and its short context.</param>
    /// <param name="cancellationToken">The cancellation token; the caller's time budget goes through it.</param>
    /// <returns>
    /// The classification, or an error: <see cref="AIErrors.InvalidRequest"/> for a blank message,
    /// <see cref="AIErrors.ClassificationFailed"/> when the classifier could not decide, or the provider's own error.
    /// </returns>
    Task<Result<RequestClassification>> ClassifyAsync(
        ClassificationRequest request,
        CancellationToken cancellationToken = default);
}
