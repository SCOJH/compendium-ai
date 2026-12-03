// -----------------------------------------------------------------------
// <copyright file="EmbeddingRequestClassifierTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Tests.TestSupport;

namespace Compendium.Adapters.Classification.Tests.Services;

public class EmbeddingRequestClassifierTests
{
    /// <summary>Three classes on three axes; the need <c>code</c> towards simple and standard, away from complex.</summary>
    internal static CentroidModel AxisModel() => new()
    {
        EmbeddingModel = "axis-3",
        Dimensions = 3,
        Complexity =
        [
            new ComplexityCentroid { Complexity = RequestComplexity.Simple, Vector = [1, 0, 0] },
            new ComplexityCentroid { Complexity = RequestComplexity.Standard, Vector = [0, 1, 0] },
            new ComplexityCentroid { Complexity = RequestComplexity.Complex, Vector = [0, 0, 1] },
        ],
        Needs =
        [
            new NeedCentroids { Need = "code", Present = [1, 1, 0], Absent = [0, 0, 1] },
            new NeedCentroids { Need = "math", Present = [0, 0, 1], Absent = [1, 1, 0] },
        ],
    };

    private static (EmbeddingRequestClassifier Classifier, HashingEmbedder Embedder) Create(
        float[] vector,
        EmbeddingRequestClassifierOptions? options = null)
    {
        var embedder = new HashingEmbedder { Vectors = _ => vector };
        return (new EmbeddingRequestClassifier(embedder, AxisModel(), options), embedder);
    }

    [Fact]
    public async Task ClassifyAsync_ReturnsTheNearestCentroidWithItsMarginConfidenceAndNeeds()
    {
        var (classifier, _) = Create([0.9f, 0.3f, 0f]);

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });

        result.IsSuccess.Should().BeTrue();
        var norm = Math.Sqrt(0.9 * 0.9 + 0.3 * 0.3);
        result.Value.Complexity.Should().Be(RequestComplexity.Simple);
        result.Value.Margin.Should().BeApproximately((0.9 - 0.3) / norm, 1e-6);
        result.Value.Confidence.Should().BeGreaterThan(0.99);
        result.Value.Needs.Should().Equal("code");
        result.Value.Stage.Should().Be(ClassificationStage.Embeddings);
        result.Value.Provider.Should().BeNull();
        result.Value.Model.Should().BeNull();
    }

    [Fact]
    public async Task ClassifyAsync_EqualSimilarities_GiveNoMarginAndAThirdOfConfidence()
    {
        var (classifier, _) = Create([1f, 1f, 1f]);

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });

        result.Value.Margin.Should().BeApproximately(0, 1e-9);
        result.Value.Confidence.Should().BeApproximately(1.0 / 3, 1e-9);
    }

    [Fact]
    public async Task ClassifyAsync_ConfidenceIsTheSoftmaxAtTheTemperature()
    {
        var (classifier, _) = Create([0f, 0.6f, 0.8f], new EmbeddingRequestClassifierOptions { Temperature = 0.5 });

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "plan it" });

        // Similarities 0, 0.6, 0.8: complex wins by 0.2.
        var expected = 1 / (1 + Math.Exp(-0.2 / 0.5) + Math.Exp(-0.8 / 0.5));
        result.Value.Complexity.Should().Be(RequestComplexity.Complex);
        result.Value.Confidence.Should().BeApproximately(expected, 1e-6);
        result.Value.Needs.Should().Equal("math");
    }

    [Fact]
    public async Task ClassifyAsync_EmbedsTheTrimmedCutMessageWithTheCentroidsModel()
    {
        var (classifier, embedder) = Create([1f, 0f, 0f], new EmbeddingRequestClassifierOptions { MaxInputCharacters = 5 });

        await classifier.ClassifyAsync(new ClassificationRequest
        {
            Message = "  abcdefgh ",
            Context = ["ignored turn"],
            TenantId = "tenant-1",
            UserId = "user-1",
        });

        var sent = embedder.Requests.Should().ContainSingle().Subject;
        sent.Model.Should().Be("axis-3");
        sent.Inputs.Should().Equal("abcde");
        sent.TenantId.Should().Be("tenant-1");
        sent.UserId.Should().Be("user-1");
    }

    [Fact]
    public async Task ClassifyAsync_CutDoesNotSplitASurrogatePair()
    {
        var (classifier, embedder) = Create([1f, 0f, 0f], new EmbeddingRequestClassifierOptions { MaxInputCharacters = 3 });

        await classifier.ClassifyAsync(new ClassificationRequest { Message = "ab😀c" });

        embedder.Requests.Single().Inputs.Should().Equal("ab");
    }

    [Fact]
    public async Task ClassifyAsync_ProviderError_IsReturnedAsItIs()
    {
        var (classifier, embedder) = Create([1f, 0f, 0f]);
        embedder.FailWith = AIErrors.ProviderUnavailable("tei");

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.ProviderUnavailable");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ClassifyAsync_EmbeddingOfAnotherLength_FailsTheClassification(int length)
    {
        var (classifier, _) = Create(Enumerable.Repeat(1f, length).ToArray());

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.ClassificationFailed");
    }

    [Fact]
    public async Task ClassifyAsync_NonFiniteOrZeroEmbedding_FailsTheClassification()
    {
        foreach (var vector in new[] { new[] { float.NaN, 0f, 0f }, new[] { 0f, 0f, 0f } })
        {
            var (classifier, _) = Create(vector);

            var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });

            result.Error.Code.Should().Be("AI.ClassificationFailed");
        }
    }

    [Fact]
    public async Task ClassifyAsync_NoEmbeddingInTheAnswer_FailsTheClassification()
    {
        var embedder = new EmptyEmbedder();
        var classifier = new EmbeddingRequestClassifier(embedder, AxisModel());

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });

        result.Error.Code.Should().Be("AI.ClassificationFailed");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ClassifyAsync_BlankMessage_IsInvalidWithoutAnyCall(string message)
    {
        var (classifier, embedder) = Create([1f, 0f, 0f]);

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = message });

        result.Error.Code.Should().Be("AI.InvalidRequest");
        embedder.Requests.Should().BeEmpty();
    }

    [Fact]
    public void Constructor_InvalidCentroidsOrOptions_Throw()
    {
        var embedder = new HashingEmbedder();

        var badModel = () => new EmbeddingRequestClassifier(embedder, AxisModel() with { Dimensions = 4 });
        var badOptions = () => new EmbeddingRequestClassifier(embedder, AxisModel(), new EmbeddingRequestClassifierOptions { Temperature = 0 });

        badModel.Should().Throw<ArgumentException>().WithParameterName("centroids");
        badOptions.Should().Throw<ArgumentException>().WithParameterName("options");
    }

    private sealed class EmptyEmbedder : IAIProvider
    {
        private readonly HashingEmbedder _inner = new();

        public string ProviderId => "empty";

        public Task<Result<EmbeddingResponse>> EmbedAsync(EmbeddingRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(new EmbeddingResponse
            {
                Model = request.Model,
                Embeddings = [],
                Usage = new EmbeddingUsage { PromptTokens = 0 },
            }));

        public Task<Result<CompletionResponse>> CompleteAsync(CompletionRequest request, CancellationToken cancellationToken = default) =>
            _inner.CompleteAsync(request, cancellationToken);

        public IAsyncEnumerable<Result<CompletionChunk>> StreamCompleteAsync(CompletionRequest request, CancellationToken cancellationToken = default) =>
            _inner.StreamCompleteAsync(request, cancellationToken);

        public Task<Result<IReadOnlyList<AIModel>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            _inner.ListModelsAsync(cancellationToken);

        public Task<Result> HealthCheckAsync(CancellationToken cancellationToken = default) => _inner.HealthCheckAsync(cancellationToken);
    }
}
