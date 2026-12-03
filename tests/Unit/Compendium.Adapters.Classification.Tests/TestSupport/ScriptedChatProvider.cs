// -----------------------------------------------------------------------
// <copyright file="ScriptedChatProvider.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace Compendium.Adapters.Classification.Tests.TestSupport;

/// <summary>
/// A chat provider that answers recorded responses, no network: each call gets the next answer, the last one repeating.
/// </summary>
internal sealed class ScriptedChatProvider : IAIProvider
{
    private readonly Queue<Result<CompletionResponse>> _answers = new();
    private Result<CompletionResponse>? _last;

    public string ProviderId { get; init; } = "mistral";

    /// <summary>What <see cref="SupportsJsonSchema"/> answers.</summary>
    public bool ConstrainsSchema { get; init; } = true;

    public List<CompletionRequest> Requests { get; } = [];

    public ScriptedChatProvider Answers(string content, string model = "small-model-2512", FinishReason finish = FinishReason.Stop)
    {
        _answers.Enqueue(Result.Success(new CompletionResponse
        {
            Id = $"cmpl-{_answers.Count}",
            Model = model,
            Content = content,
            FinishReason = finish,
            Usage = new UsageStats { PromptTokens = 300, CompletionTokens = 20 },
        }));
        return this;
    }

    public ScriptedChatProvider Fails(Error error)
    {
        _answers.Enqueue(Result.Failure<CompletionResponse>(error));
        return this;
    }

    public bool SupportsJsonSchema(string model) => ConstrainsSchema;

    public Task<Result<CompletionResponse>> CompleteAsync(CompletionRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        _last = _answers.Count > 0 ? _answers.Dequeue() : _last ?? throw new InvalidOperationException("No answer scripted.");
        return Task.FromResult(_last);
    }

    public async IAsyncEnumerable<Result<CompletionChunk>> StreamCompleteAsync(
        CompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        throw new NotSupportedException();
#pragma warning disable CS0162 // An iterator needs a yield.
        yield break;
#pragma warning restore CS0162
    }

    public Task<Result<EmbeddingResponse>> EmbedAsync(EmbeddingRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Result<IReadOnlyList<AIModel>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Result> HealthCheckAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

/// <summary>A classifier that answers a fixed result and counts its calls.</summary>
internal sealed class StubClassifier : IRequestClassifier
{
    private readonly Result<RequestClassification> _answer;

    public StubClassifier(Result<RequestClassification> answer) => _answer = answer;

    public int Calls { get; private set; }

    public static StubClassifier Answering(RequestComplexity complexity, double? margin, ClassificationStage stage = ClassificationStage.Embeddings) =>
        new(Result.Success(new RequestClassification
        {
            Complexity = complexity,
            Confidence = 0.8,
            Margin = margin,
            Stage = stage,
        }));

    public Task<Result<RequestClassification>> ClassifyAsync(ClassificationRequest request, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(_answer);
    }
}
