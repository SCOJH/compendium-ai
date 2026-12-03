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
    /// The share of the held-out messages having a need in which it must be detected: 30 %, where a classifier that
    /// never detects it gets 0. Measured: code 3/8, math 4/7, web_search 2/6, writing 3/9. The precision of each need
    /// must also beat its share of the held-out messages, which is what a classifier always detecting it gets.
    /// </summary>
    private const double MinNeedRecall = 0.30;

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
        var needs = RequestCorpus.All.SelectMany(e => e.Needs).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var detections = needs.ToDictionary(n => n, _ => (TruePositives: 0, FalsePositives: 0, FalseNegatives: 0), StringComparer.Ordinal);
        var confusion = new Dictionary<(RequestComplexity Expected, RequestComplexity Actual), int>();
        foreach (var entry in RequestCorpus.Test)
        {
            var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = entry.Text });
            result.IsSuccess.Should().BeTrue();
            var classification = result.Value;

            right += classification.Complexity == entry.Complexity ? 1 : 0;
            needsRight += classification.Needs.SequenceEqual(entry.Needs.Order(StringComparer.Ordinal)) ? 1 : 0;
            belowMargin += classification.Margin < RequestClassifierOptions.DefaultMarginThreshold ? 1 : 0;
            foreach (var need in needs)
            {
                var (expected, actual) = (entry.Needs.Contains(need), classification.Needs.Contains(need));
                var (truePositives, falsePositives, falseNegatives) = detections[need];
                detections[need] = (
                    truePositives + (expected && actual ? 1 : 0),
                    falsePositives + (!expected && actual ? 1 : 0),
                    falseNegatives + (expected && !actual ? 1 : 0));
            }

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

        foreach (var (need, (truePositives, falsePositives, falseNegatives)) in detections)
        {
            _output.WriteLine($"  need {need}: precision {truePositives}/{truePositives + falsePositives}, " +
                              $"recall {truePositives}/{truePositives + falseNegatives}");
        }

        accuracy.Should().BeGreaterThanOrEqualTo(MinAccuracy);
        foreach (var (need, (truePositives, falsePositives, falseNegatives)) in detections)
        {
            var precision = truePositives + falsePositives == 0 ? 0 : (double)truePositives / (truePositives + falsePositives);
            var recall = (double)truePositives / (truePositives + falseNegatives);
            var prevalence = (double)(truePositives + falseNegatives) / total;
            precision.Should().BeGreaterThan(prevalence, $"the precision of the need {need}");
            recall.Should().BeGreaterThanOrEqualTo(MinNeedRecall, $"the recall of the need {need}");
        }
    }
}
