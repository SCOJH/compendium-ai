// -----------------------------------------------------------------------
// <copyright file="ClassifierLatencyBenchTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using Compendium.Adapters.Classification.Tests.Corpus;
using Compendium.Adapters.Classification.Tests.TestSupport;
using Xunit.Abstractions;

namespace Compendium.Adapters.Classification.Tests.Bench;

/// <summary>
/// Latency of the embeddings stage on the held-out corpus, without network: the embeddings are computed once and
/// replayed, so the measure is the classifier's own work (request, checks, cosines, softmax, needs), the part this
/// package owns. The embedding call of a real provider comes on top and is measured where that provider runs.
/// </summary>
public class ClassifierLatencyBenchTests
{
    /// <summary>The p95 budget of the classifier's own work, in milliseconds.</summary>
    private const double MaxP95Milliseconds = 50;

    private const int Rounds = 20;

    private readonly ITestOutputHelper _output;

    public ClassifierLatencyBenchTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task EmbeddingStage_P95_StaysUnderTheBudget()
    {
        var model = await CorpusAccuracyTests.TrainOnCorpusAsync(new HashingEmbedder());
        var replayed = RequestCorpus.Test.ToDictionary(e => e.Text, e => HashingEmbedder.Embed(e.Text));
        var classifier = new EmbeddingRequestClassifier(new HashingEmbedder { Vectors = text => replayed[text] }, model);
        var requests = RequestCorpus.Test.Select(e => new ClassificationRequest { Message = e.Text }).ToList();

        foreach (var request in requests)
        {
            (await classifier.ClassifyAsync(request)).IsSuccess.Should().BeTrue();
        }

        var samples = new List<double>(Rounds * requests.Count);
        for (var round = 0; round < Rounds; round++)
        {
            foreach (var request in requests)
            {
                var started = Stopwatch.GetTimestamp();
                await classifier.ClassifyAsync(request);
                samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }

        samples.Sort();
        var p50 = Percentile(samples, 0.50);
        var p95 = Percentile(samples, 0.95);
        _output.WriteLine(
            $"{samples.Count} classifications, {model.Dimensions} dimensions, {model.Needs.Count} needs: " +
            $"p50 {p50:F3} ms, p95 {p95:F3} ms, max {samples[^1]:F3} ms");

        p95.Should().BeLessThanOrEqualTo(MaxP95Milliseconds);
    }

    private static double Percentile(List<double> sorted, double rank) =>
        sorted[(int)Math.Ceiling(rank * sorted.Count) - 1];
}
