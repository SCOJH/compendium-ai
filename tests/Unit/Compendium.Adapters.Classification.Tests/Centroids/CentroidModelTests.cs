// -----------------------------------------------------------------------
// <copyright file="CentroidModelTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Tests.Services;

namespace Compendium.Adapters.Classification.Tests.Centroids;

public class CentroidModelTests
{
    [Fact]
    public void ToJson_ThenParse_GivesTheSameModel()
    {
        var model = EmbeddingRequestClassifierTests.AxisModel();

        var json = model.ToJson();
        var parsed = CentroidModel.Parse(json);

        json.Should().Contain("\"embeddingModel\": \"axis-3\"").And.Contain("\"complexity\": \"standard\"");
        parsed.IsSuccess.Should().BeTrue();
        parsed.Value.FormatVersion.Should().Be(CentroidModel.CurrentFormatVersion);
        parsed.Value.Should().BeEquivalentTo(model);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"embeddingModel\":\"m\"}")]
    public void Parse_UnreadableJson_IsInvalid(string json)
    {
        var parsed = CentroidModel.Parse(json);

        parsed.IsFailure.Should().BeTrue();
        parsed.Error.Code.Should().Be("AI.InvalidRequest");
    }

    public static TheoryData<string, CentroidModel> InvalidModels()
    {
        var model = EmbeddingRequestClassifierTests.AxisModel();
        var complexity = model.Complexity;
        return new TheoryData<string, CentroidModel>
        {
            { "format", model with { FormatVersion = 2 } },
            { "no embedding model", model with { EmbeddingModel = " " } },
            { "no dimensions", model with { Dimensions = 0 } },
            { "missing class", model with { Complexity = complexity.Take(2).ToList() } },
            { "repeated class", model with { Complexity = [.. complexity, complexity[0]] } },
            { "null centroids", model with { Complexity = null! } },
            { "null needs", model with { Needs = null! } },
            { "null class centroid", model with { Complexity = [null!, complexity[1], complexity[2]] } },
            { "null need centroids", model with { Needs = [model.Needs[0], null!] } },
            { "repeated need", model with { Needs = [model.Needs[0], model.Needs[0]] } },
            { "blank need", model with { Needs = [model.Needs[0] with { Need = "" }] } },
            { "short vector", model with { Complexity = [complexity[0] with { Vector = [1, 0] }, complexity[1], complexity[2]] } },
            { "zero vector", model with { Complexity = [complexity[0] with { Vector = [0, 0, 0] }, complexity[1], complexity[2]] } },
        };
    }

    [Theory]
    [MemberData(nameof(InvalidModels))]
    public void Validate_ModelThatDoesNotHoldTogether_IsInvalid(string reason, CentroidModel model)
    {
        var valid = model.Validate();

        valid.IsFailure.Should().BeTrue(reason);
        valid.Error.Code.Should().Be("AI.InvalidRequest");
        CentroidModel.Parse(model.ToJson()).IsFailure.Should().BeTrue(reason);
    }

    [Fact]
    public void Validate_NoDimensions_IsRefusedForThatReason()
    {
        var valid = (EmbeddingRequestClassifierTests.AxisModel() with { Dimensions = 0 }).Validate();

        valid.Error.Message.Should().Contain("dimensions 0 is below 1");
    }

    [Fact]
    public void Validate_InfiniteNeedVector_IsInvalid()
    {
        var model = EmbeddingRequestClassifierTests.AxisModel();

        var valid = (model with { Needs = [model.Needs[0] with { Absent = [float.PositiveInfinity, 0, 0] }] }).Validate();

        valid.Error.Code.Should().Be("AI.InvalidRequest");
    }

    [Fact]
    public void Validate_UnknownClass_IsInvalid()
    {
        var model = EmbeddingRequestClassifierTests.AxisModel();
        var json = model.ToJson().Replace("\"complex\"", "\"standard\"").Replace("\"standard\"", "\"simple\"");

        CentroidModel.Parse(json).IsFailure.Should().BeTrue();
        (model with
        {
            Complexity = [.. model.Complexity, model.Complexity[0] with { Complexity = (RequestComplexity)7 }],
        }).Validate().IsFailure.Should().BeTrue();
    }
}
