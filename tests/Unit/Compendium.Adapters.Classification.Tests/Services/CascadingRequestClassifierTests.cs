// -----------------------------------------------------------------------
// <copyright file="CascadingRequestClassifierTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Tests.TestSupport;

namespace Compendium.Adapters.Classification.Tests.Services;

public class CascadingRequestClassifierTests
{
    private static readonly ClassificationRequest Request = new() { Message = "Combien font 12 fois 7 ?" };

    [Fact]
    public async Task ClassifyAsync_MarginAtOrAboveTheThreshold_KeepsThePrimaryWithoutCallingTheFallback()
    {
        var primary = StubClassifier.Answering(RequestComplexity.Simple, margin: 0.10);
        var fallback = StubClassifier.Answering(RequestComplexity.Complex, margin: null, ClassificationStage.Model);

        var result = await new CascadingRequestClassifier(primary, fallback, marginThreshold: 0.10).ClassifyAsync(Request);

        result.IsSuccess.Should().BeTrue();
        result.Value.Complexity.Should().Be(RequestComplexity.Simple);
        result.Value.Stage.Should().Be(ClassificationStage.Embeddings);
        fallback.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ClassifyAsync_MarginBelowTheThreshold_AnswersTheFallback()
    {
        var primary = StubClassifier.Answering(RequestComplexity.Simple, margin: 0.09);
        var fallback = StubClassifier.Answering(RequestComplexity.Complex, margin: null, ClassificationStage.Model);

        var result = await new CascadingRequestClassifier(primary, fallback, marginThreshold: 0.10).ClassifyAsync(Request);

        result.IsSuccess.Should().BeTrue();
        result.Value.Complexity.Should().Be(RequestComplexity.Complex);
        result.Value.Stage.Should().Be(ClassificationStage.Model);
        primary.Calls.Should().Be(1);
        fallback.Calls.Should().Be(1);
    }

    [Fact]
    public async Task ClassifyAsync_PrimaryWithoutMargin_AnswersTheFallback()
    {
        var primary = StubClassifier.Answering(RequestComplexity.Standard, margin: null);
        var fallback = StubClassifier.Answering(RequestComplexity.Simple, margin: null, ClassificationStage.Model);

        var result = await new CascadingRequestClassifier(primary, fallback).ClassifyAsync(Request);

        result.Value.Complexity.Should().Be(RequestComplexity.Simple);
        fallback.Calls.Should().Be(1);
    }

    [Fact]
    public async Task ClassifyAsync_PrimaryFails_ReturnsItsErrorWithoutCallingTheFallback()
    {
        var primary = new StubClassifier(Result.Failure<RequestClassification>(AIErrors.ProviderUnavailable("tei")));
        var fallback = StubClassifier.Answering(RequestComplexity.Simple, margin: null, ClassificationStage.Model);

        var result = await new CascadingRequestClassifier(primary, fallback).ClassifyAsync(Request);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.ProviderUnavailable");
        fallback.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ClassifyAsync_FallbackFails_ReturnsItsErrorNotThePrimaryClassification()
    {
        var primary = StubClassifier.Answering(RequestComplexity.Simple, margin: 0.01);
        var fallback = new StubClassifier(Result.Failure<RequestClassification>(AIErrors.RateLimitExceeded()));

        var result = await new CascadingRequestClassifier(primary, fallback).ClassifyAsync(Request);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.RateLimitExceeded");
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(2.01)]
    [InlineData(double.NaN)]
    public void Constructor_MarginThresholdOutOfRange_Throws(double threshold)
    {
        var stub = StubClassifier.Answering(RequestComplexity.Simple, margin: 0.5);

        var act = () => new CascadingRequestClassifier(stub, stub, threshold);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
