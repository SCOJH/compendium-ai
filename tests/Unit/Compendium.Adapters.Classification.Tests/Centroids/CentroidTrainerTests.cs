// -----------------------------------------------------------------------
// <copyright file="CentroidTrainerTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Tests.TestSupport;

namespace Compendium.Adapters.Classification.Tests.Centroids;

public class CentroidTrainerTests
{
    private static LabeledRequest Example(string message, RequestComplexity complexity, params string[] needs) =>
        new() { Message = message, Complexity = complexity, Needs = needs };

    private static readonly LabeledRequest[] Examples =
    [
        Example("a", RequestComplexity.Simple),
        Example("b", RequestComplexity.Simple, "math"),
        Example("c", RequestComplexity.Standard, "code"),
        Example("d", RequestComplexity.Complex, "code", "math"),
    ];

    private static readonly float[][] Vectors =
    [
        [2, 0, 0],
        [0, 1, 0],
        [0, 3, 0],
        [0, 0, 1],
    ];

    [Fact]
    public void Train_EachCentroidIsTheNormalizedMeanOfTheNormalizedExamples()
    {
        var model = CentroidTrainer.Train("axis-3", Examples, Vectors);

        model.IsSuccess.Should().BeTrue();
        var half = (float)Math.Sqrt(0.5);
        model.Value.EmbeddingModel.Should().Be("axis-3");
        model.Value.Dimensions.Should().Be(3);
        model.Value.Complexity.Select(c => c.Complexity).Should().Equal(
            RequestComplexity.Simple, RequestComplexity.Standard, RequestComplexity.Complex);
        model.Value.Complexity[0].Vector.Should().BeEquivalentTo(new[] { half, half, 0f }, o => o.Using<float>(
            ctx => ctx.Subject.Should().BeApproximately(ctx.Expectation, 1e-6f)).WhenTypeIs<float>());
        model.Value.Complexity[0].Examples.Should().Be(2);
        model.Value.Complexity[1].Vector.Should().Equal(0f, 1f, 0f);
        model.Value.Complexity[2].Vector.Should().Equal(0f, 0f, 1f);
    }

    [Fact]
    public void Train_EachNeedGetsTheCentroidsOfTheExamplesWithAndWithoutIt_InOrdinalOrder()
    {
        var model = CentroidTrainer.Train("axis-3", Examples, Vectors).Value;

        model.Needs.Select(n => n.Need).Should().Equal("code", "math");
        var code = model.Needs[0];
        code.Examples.Should().Be(2);
        code.Present[0].Should().Be(0f);
        code.Present[1].Should().BeApproximately((float)Math.Sqrt(0.5), 1e-6f);
        code.Absent[0].Should().BeApproximately((float)Math.Sqrt(0.5), 1e-6f);
        code.Absent[2].Should().Be(0f);
    }

    public static TheoryData<string, LabeledRequest[], float[][]> UntrainableCorpora() => new()
    {
        { "empty", [], [] },
        { "fewer vectors", Examples, Vectors.Take(3).ToArray() },
        { "missing class", Examples.Take(3).ToArray(), Vectors.Take(3).ToArray() },
        { "zero vector", Examples, [[0, 0, 0], .. Vectors.Skip(1)] },
        { "other length", Examples, [[1, 0], .. Vectors.Skip(1)] },
        { "NaN", Examples, [[float.NaN, 0, 0], .. Vectors.Skip(1)] },
        { "need everywhere", Examples.Select(e => e with { Needs = ["code"] }).ToArray(), Vectors },
    };

    [Theory]
    [MemberData(nameof(UntrainableCorpora))]
    public void Train_CorpusThatCannotTrain_IsInvalid(string reason, LabeledRequest[] examples, float[][] vectors)
    {
        var model = CentroidTrainer.Train("axis-3", examples, vectors);

        model.IsFailure.Should().BeTrue(reason);
        model.Error.Code.Should().Be("AI.InvalidRequest");
    }

    [Fact]
    public async Task TrainAsync_EmbedsTheCutMessagesInBatchesWithTheModel()
    {
        var embedder = new HashingEmbedder();
        var examples = Examples.Append(Example("  0123456789  ", RequestComplexity.Standard)).ToList();

        var model = await CentroidTrainer.TrainAsync(embedder, HashingEmbedder.Model, examples, maxInputCharacters: 4, batchSize: 2);

        model.IsSuccess.Should().BeTrue();
        model.Value.Dimensions.Should().Be(HashingEmbedder.Dimensions);
        embedder.Requests.Select(r => r.Inputs.Count).Should().Equal(2, 2, 1);
        embedder.Requests.Should().OnlyContain(r => r.Model == HashingEmbedder.Model);
        embedder.Requests[2].Inputs.Should().Equal("0123");
    }

    [Fact]
    public async Task TrainAsync_GivesTheSameCentroidsAsTrainOnTheSameEmbeddings()
    {
        var embedder = new HashingEmbedder();

        var trained = await CentroidTrainer.TrainAsync(embedder, HashingEmbedder.Model, Examples);
        var direct = CentroidTrainer.Train(HashingEmbedder.Model, Examples, Examples.Select(e => HashingEmbedder.Embed(e.Message)).ToList());

        trained.Value.Should().BeEquivalentTo(direct.Value);
    }

    [Fact]
    public async Task TrainAsync_ProviderError_IsReturnedAsItIs()
    {
        var embedder = new HashingEmbedder { FailWith = AIErrors.InvalidApiKey() };

        var model = await CentroidTrainer.TrainAsync(embedder, HashingEmbedder.Model, Examples);

        model.Error.Code.Should().Be("AI.InvalidApiKey");
    }

    [Fact]
    public async Task TrainAsync_AnswerWithTheWrongEmbeddings_FailsTheTraining()
    {
        var model = await CentroidTrainer.TrainAsync(new ShuffledEmbedder(), HashingEmbedder.Model, Examples);

        model.Error.Code.Should().Be("AI.ClassificationFailed");
    }

    [Fact]
    public async Task TrainAsync_InvalidArguments_Throw()
    {
        var embedder = new HashingEmbedder();

        await FluentActions.Awaiting(() => CentroidTrainer.TrainAsync(embedder, "m", Examples, maxInputCharacters: 0))
            .Should().ThrowAsync<ArgumentOutOfRangeException>();
        await FluentActions.Awaiting(() => CentroidTrainer.TrainAsync(embedder, "m", Examples, batchSize: 0))
            .Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    /// <summary>Answers each batch with its first embedding twice, at the same index.</summary>
    private sealed class ShuffledEmbedder : IAIProvider
    {
        private readonly HashingEmbedder _inner = new();

        public string ProviderId => "shuffled";

        public async Task<Result<EmbeddingResponse>> EmbedAsync(EmbeddingRequest request, CancellationToken cancellationToken = default)
        {
            var answer = (await _inner.EmbedAsync(request, cancellationToken)).Value;
            return Result.Success(answer with { Embeddings = answer.Embeddings.Select(e => e with { Index = 0 }).ToList() });
        }

        public Task<Result<CompletionResponse>> CompleteAsync(CompletionRequest request, CancellationToken cancellationToken = default) =>
            _inner.CompleteAsync(request, cancellationToken);

        public IAsyncEnumerable<Result<CompletionChunk>> StreamCompleteAsync(CompletionRequest request, CancellationToken cancellationToken = default) =>
            _inner.StreamCompleteAsync(request, cancellationToken);

        public Task<Result<IReadOnlyList<AIModel>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            _inner.ListModelsAsync(cancellationToken);

        public Task<Result> HealthCheckAsync(CancellationToken cancellationToken = default) => _inner.HealthCheckAsync(cancellationToken);
    }
}
