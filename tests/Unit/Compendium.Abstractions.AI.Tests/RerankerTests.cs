// -----------------------------------------------------------------------
// <copyright file="RerankerTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Tests;

public sealed class RerankerTests
{
    [Fact]
    public async Task RerankWithUsageAsync_ByDefault_ReturnsTheRankingWithoutUsage()
    {
        // Arrange
        IReranker reranker = new FixedReranker(Result.Success<IReadOnlyList<RerankedDocument>>(
            [new RerankedDocument { Index = 1, RelevanceScore = 0.9 }, new RerankedDocument { Index = 0, RelevanceScore = 0.2 }]));

        // Act
        var result = await reranker.RerankWithUsageAsync("q", ["a", "b"], new RerankOptions(), CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Documents.Select(d => d.Index).Should().Equal(1, 0);
        result.Value.Usage.Should().BeNull();
    }

    [Fact]
    public async Task RerankWithUsageAsync_ByDefault_KeepsTheError()
    {
        // Arrange
        IReranker reranker = new FixedReranker(Result.Failure<IReadOnlyList<RerankedDocument>>(AIErrors.InvalidApiKey()));

        // Act
        var result = await reranker.RerankWithUsageAsync("q", ["a"], new RerankOptions(), CancellationToken.None);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.InvalidApiKey");
    }

    [Fact]
    public void RerankUsage_Equality_BasedOnValues()
    {
        // Arrange
        var a = new RerankUsage { Model = "m", Requests = 2, Tokens = 10, Bytes = 100 };

        // Act & Assert
        a.Should().Be(new RerankUsage { Model = "m", Requests = 2, Tokens = 10, Bytes = 100 });
        a.Should().NotBe(a with { Tokens = null });
    }

    /// <summary>A reranker that implements only <see cref="IReranker.RerankAsync"/>, as one written before usage.</summary>
    private sealed class FixedReranker(Result<IReadOnlyList<RerankedDocument>> answer) : IReranker
    {
        public Task<Result<IReadOnlyList<RerankedDocument>>> RerankAsync(
            string query,
            IReadOnlyList<string> documents,
            RerankOptions opts,
            CancellationToken ct) => Task.FromResult(answer);
    }
}
