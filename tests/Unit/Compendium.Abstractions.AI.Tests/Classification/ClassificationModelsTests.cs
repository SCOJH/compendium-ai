// -----------------------------------------------------------------------
// <copyright file="ClassificationModelsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using Compendium.Abstractions.AI.Classification;

namespace Compendium.Abstractions.AI.Tests.Classification;

public class ClassificationModelsTests
{
    [Fact]
    public void ClassificationRequest_Defaults_HaveNoContextAndNoIds()
    {
        var request = new ClassificationRequest { Message = "hello" };

        request.Context.Should().BeEmpty();
        request.TenantId.Should().BeNull();
        request.UserId.Should().BeNull();
    }

    [Fact]
    public void RequestClassification_Defaults_HaveNoNeedsNoMarginAndNoModel()
    {
        var classification = new RequestClassification
        {
            Complexity = RequestComplexity.Simple,
            Confidence = 0.9,
            Stage = ClassificationStage.Embeddings,
        };

        classification.Needs.Should().BeEmpty();
        classification.Margin.Should().BeNull();
        classification.Provider.Should().BeNull();
        classification.Model.Should().BeNull();
    }

    [Fact]
    public void RequestClassification_SerializesItsEnumsByName()
    {
        var json = JsonSerializer.Serialize(new RequestClassification
        {
            Complexity = RequestComplexity.Complex,
            Confidence = 0.5,
            Stage = ClassificationStage.Model,
        });

        json.Should().Contain("\"Complexity\":\"Complex\"").And.Contain("\"Stage\":\"Model\"");
    }

    [Fact]
    public async Task IRequestClassifier_CanBeSubstituted()
    {
        var classifier = Substitute.For<IRequestClassifier>();
        var request = new ClassificationRequest { Message = "hello" };
        classifier.ClassifyAsync(request, Arg.Any<CancellationToken>())
            .Returns(Result.Failure<RequestClassification>(AIErrors.ClassificationFailed("down")));

        var result = await classifier.ClassifyAsync(request);

        result.Error.Code.Should().Be("AI.ClassificationFailed");
    }
}
