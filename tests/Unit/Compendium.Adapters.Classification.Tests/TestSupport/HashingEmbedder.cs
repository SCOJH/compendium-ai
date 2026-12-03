// -----------------------------------------------------------------------
// <copyright file="HashingEmbedder.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Text;

namespace Compendium.Adapters.Classification.Tests.TestSupport;

/// <summary>
/// A deterministic embedder, no network: signed feature hashing of the lowercased words and of their character
/// trigrams (FNV-1a, <see cref="Dimensions"/> buckets). It stands for an embedding model in the tests: lexical, not
/// semantic, so the precision measured with it is a floor for the classifier, not the precision of a real model.
/// </summary>
internal sealed class HashingEmbedder : IAIProvider
{
    public const string Model = "test-hashing-512";
    public const int Dimensions = 512;

    public string ProviderId => "test-embedder";

    public List<EmbeddingRequest> Requests { get; } = [];

    /// <summary>When set, every embedding call answers this error.</summary>
    public Error? FailWith { get; set; }

    /// <summary>When set, the embedding of every input, in place of the hashed one.</summary>
    public Func<string, float[]>? Vectors { get; set; }

    public Task<Result<EmbeddingResponse>> EmbedAsync(EmbeddingRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        if (FailWith is { } error)
        {
            return Task.FromResult(Result.Failure<EmbeddingResponse>(error));
        }

        return Task.FromResult(Result.Success(new EmbeddingResponse
        {
            Model = request.Model,
            Embeddings = request.Inputs.Select((text, i) => new Embedding { Index = i, Vector = Vectors?.Invoke(text) ?? Embed(text) }).ToList(),
            Usage = new EmbeddingUsage { PromptTokens = request.Inputs.Sum(t => t.Length / 4) },
        }));
    }

    public static float[] Embed(string text)
    {
        var vector = new float[Dimensions];
        var words = new StringBuilder();
        foreach (var c in text.ToLowerInvariant())
        {
            words.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }

        foreach (var word in words.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Add(vector, "w:" + word, 1f);
            var padded = $"<{word}>";
            for (var i = 0; i + 3 <= padded.Length; i++)
            {
                Add(vector, "t:" + padded.Substring(i, 3), 0.5f);
            }
        }

        // A message with no word at all still gets a vector, so the test embedder never answers zeros.
        Add(vector, "bias", 0.01f);
        return vector;
    }

    private static void Add(float[] vector, string feature, float weight)
    {
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(feature))
        {
            hash = (hash ^ b) * 16777619u;
        }

        vector[hash % Dimensions] += (hash & 0x80000000u) == 0 ? weight : -weight;
    }

    public Task<Result<CompletionResponse>> CompleteAsync(CompletionRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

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

    public Task<Result<IReadOnlyList<AIModel>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Result> HealthCheckAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
