// -----------------------------------------------------------------------
// <copyright file="CorpusAccuracyTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Tests.TestSupport;
using Xunit.Abstractions;

namespace Compendium.Adapters.Classification.Tests.Corpus;

/// <summary>
/// The embedding classifier on the fixed corpus: centroids learned on the <c>train</c> part, measured on the held-out
/// <c>test</c> part, with the deterministic test embedder (<see cref="HashingEmbedder"/>). The thresholds below are what
/// that embedder reaches, minus a small margin; a real embedding model is measured on its own corpus by its caller.
/// </summary>
public class CorpusAccuracyTests
{
    /// <summary>
    /// The share of held-out messages whose class must be right: 60 %. Measured: 28 of 44 (63.6 %), against 33 % by chance.
    /// </summary>
    private const double MinAccuracy = 0.60;

    /// <summary>
    /// The share of held-out messages whose needs must be exactly right (all four needs, present and absent): 25 %.
    /// Measured: 13 of 44 (29.5 %).
    /// </summary>
    private const double MinNeedsExactMatch = 0.25;

    private readonly ITestOutputHelper _output;

    public CorpusAccuracyTests(ITestOutputHelper output) => _output = output;

    internal static async Task<CentroidModel> TrainOnCorpusAsync(IAIProvider embedder)
    {
        var trained = await CentroidTrainer.TrainAsync(
            embedder,
            HashingEmbedder.Model,
            RequestCorpus.Train.Select(e => e.ToLabeled()).ToList());
        trained.IsSuccess.Should().BeTrue(trained.IsFailure ? trained.Error.Message : string.Empty);
        return trained.Value;
    }

    [Fact]
    public void Corpus_IsTheFixedOne()
    {
        RequestCorpus.All.Should().HaveCount(133);
        RequestCorpus.Train.Should().HaveCount(89);
        RequestCorpus.Test.Should().HaveCount(44);
        RequestCorpus.All.Select(e => e.Id).Should().OnlyHaveUniqueItems();
        RequestCorpus.All.Select(e => e.Lang).Distinct().Should().BeEquivalentTo(["en", "fr"]);
    }

    [Fact]
    public async Task HeldOutMessages_AreClassifiedAboveTheWrittenPrecision()
    {
        var embedder = new HashingEmbedder();
        var classifier = new EmbeddingRequestClassifier(embedder, await TrainOnCorpusAsync(embedder));

        var right = 0;
        var needsRight = 0;
        var belowMargin = 0;
        var confusion = new Dictionary<(RequestComplexity Expected, RequestComplexity Actual), int>();
        foreach (var entry in RequestCorpus.Test)
        {
            var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = entry.Text });
            result.IsSuccess.Should().BeTrue();
            var classification = result.Value;

            right += classification.Complexity == entry.Complexity ? 1 : 0;
            needsRight += classification.Needs.SequenceEqual(entry.Needs.Order(StringComparer.Ordinal)) ? 1 : 0;
            belowMargin += classification.Margin < RequestClassifierOptions.DefaultMarginThreshold ? 1 : 0;
            var key = (entry.Complexity, classification.Complexity);
            confusion[key] = confusion.GetValueOrDefault(key) + 1;
        }

        var total = RequestCorpus.Test.Count;
        var accuracy = (double)right / total;
        var needsExact = (double)needsRight / total;
        _output.WriteLine($"accuracy {right}/{total} = {accuracy:P1}; needs exact {needsRight}/{total} = {needsExact:P1}; " +
                          $"margin below {RequestClassifierOptions.DefaultMarginThreshold}: {belowMargin}/{total}");
        foreach (var ((expected, actual), count) in confusion.OrderBy(c => c.Key.Expected).ThenBy(c => c.Key.Actual))
        {
            _output.WriteLine($"  expected {expected}, got {actual}: {count}");
        }

        accuracy.Should().BeGreaterThanOrEqualTo(MinAccuracy);
        needsExact.Should().BeGreaterThanOrEqualTo(MinNeedsExactMatch);
    }
}
