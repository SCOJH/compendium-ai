// -----------------------------------------------------------------------
// <copyright file="ModelRequestClassifierTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Tests.TestSupport;

namespace Compendium.Adapters.Classification.Tests.Services;

public class ModelRequestClassifierTests
{
    private static readonly string[] Needs = ["code", "math", "web_search", "writing"];

    private static ModelRequestClassifierOptions Options(Action<ModelRequestClassifierOptions>? configure = null)
    {
        var options = new ModelRequestClassifierOptions { Model = "small-model-latest" };
        configure?.Invoke(options);
        return options;
    }

    [Fact]
    public async Task ClassifyAsync_AsksTheConfiguredModelForAStructuredAnswer()
    {
        var chat = new ScriptedChatProvider().Answers("""{"complexity":"simple","confidence":0.9,"needs":[]}""");
        var classifier = new ModelRequestClassifier(chat, Options(o => o.MaxContextMessages = 2), Needs);

        await classifier.ClassifyAsync(new ClassificationRequest
        {
            Message = "Combien font 12 fois 7 ?",
            Context = ["turn one", "turn two", " ", "turn three"],
            TenantId = "tenant-1",
            UserId = "user-1",
        });

        var sent = chat.Requests.Should().ContainSingle().Subject;
        sent.Model.Should().Be("small-model-latest");
        sent.Temperature.Should().Be(0);
        sent.MaxTokens.Should().Be(64);
        sent.TenantId.Should().Be("tenant-1");
        sent.UserId.Should().Be("user-1");
        sent.ResponseSchema!.Name.Should().Be("request_classification");
        sent.ResponseSchema.Parse().IsSuccess.Should().BeTrue();
        var schema = JsonDocument.Parse(sent.ResponseSchema.SchemaJson).RootElement;
        schema.GetProperty("properties").GetProperty("complexity").GetProperty("enum").EnumerateArray()
            .Select(e => e.GetString()).Should().Equal("simple", "standard", "complex");
        schema.GetProperty("properties").GetProperty("needs").GetProperty("items").GetProperty("enum").EnumerateArray()
            .Select(e => e.GetString()).Should().Equal(Needs);
        schema.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .Should().Equal("complexity", "confidence", "needs");
        schema.GetProperty("additionalProperties").GetBoolean().Should().BeFalse();
        sent.SystemPrompt.Should().Contain("\"web_search\"").And.NotContain("JSON Schema:");
        var user = sent.Messages.Should().ContainSingle().Subject;
        user.Role.Should().Be(MessageRole.User);
        user.Content.Should().Be(
            "Previous turns, oldest first:\n- turn two\n- turn three\n\nRequest to classify:\nCombien font 12 fois 7 ?"
                .ReplaceLineEndings());
    }

    [Fact]
    public async Task ClassifyAsync_ProviderThatDoesNotConstrain_GetsTheSchemaInThePrompt()
    {
        var chat = new ScriptedChatProvider { ConstrainsSchema = false }
            .Answers("""{"complexity":"simple","confidence":0.9,"needs":[]}""");
        var classifier = new ModelRequestClassifier(chat, Options(o => o.MaxContextMessages = 0), Needs);

        await classifier.ClassifyAsync(new ClassificationRequest { Message = "hi", Context = ["earlier"] });

        var sent = chat.Requests.Single();
        sent.SystemPrompt.Should().EndWith($"The answer follows this JSON Schema:\n{sent.ResponseSchema!.SchemaJson}");
        sent.Messages.Single().Content.Should().Be("Request to classify:\nhi".ReplaceLineEndings());
    }

    [Fact]
    public async Task ClassifyAsync_ReadsTheAnswer()
    {
        var chat = new ScriptedChatProvider().Answers(
            """{"complexity":"complex","confidence":0.72,"needs":["writing","code"]}""",
            model: "small-model-2512");
        var classifier = new ModelRequestClassifier(chat, Options(), Needs);

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "Design the billing system." });

        result.IsSuccess.Should().BeTrue();
        result.Value.Complexity.Should().Be(RequestComplexity.Complex);
        result.Value.Confidence.Should().Be(0.72);
        result.Value.Margin.Should().BeNull();
        result.Value.Needs.Should().Equal("code", "writing");
        result.Value.Stage.Should().Be(ClassificationStage.Model);
        result.Value.Provider.Should().Be("mistral");
        result.Value.Model.Should().Be("small-model-2512");
    }

    [Fact]
    public async Task ClassifyAsync_AnswerInACodeFenceWithoutModelName_IsRead()
    {
        var chat = new ScriptedChatProvider().Answers("```json\n{\"complexity\":\"standard\",\"confidence\":1}\n```", model: "");
        var classifier = new ModelRequestClassifier(chat, Options(), Needs);

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "Write an email." });

        result.Value.Complexity.Should().Be(RequestComplexity.Standard);
        result.Value.Needs.Should().BeEmpty();
        result.Value.Model.Should().Be("small-model-latest");
    }

    [Theory]
    [InlineData("I think it is simple.")]
    [InlineData("{\"complexity\":\"simple\",\"confidence\":0.9")]
    [InlineData("{\"complexity\":\"trivial\",\"confidence\":0.9,\"needs\":[]}")]
    [InlineData("{\"complexity\":3,\"confidence\":0.9,\"needs\":[]}")]
    [InlineData("{\"confidence\":0.9,\"needs\":[]}")]
    [InlineData("{\"complexity\":\"simple\",\"confidence\":1.2,\"needs\":[]}")]
    [InlineData("{\"complexity\":\"simple\",\"confidence\":-0.1,\"needs\":[]}")]
    [InlineData("{\"complexity\":\"simple\",\"confidence\":\"high\",\"needs\":[]}")]
    [InlineData("{\"complexity\":\"simple\",\"needs\":[]}")]
    [InlineData("{\"complexity\":\"simple\",\"confidence\":0.9,\"needs\":\"code\"}")]
    [InlineData("{\"complexity\":\"simple\",\"confidence\":0.9,\"needs\":[\"poetry\"]}")]
    [InlineData("{\"complexity\":\"simple\",\"confidence\":0.9,\"needs\":[1]}")]
    [InlineData("{\"complexity\":\"simple\",, }")]
    public async Task ClassifyAsync_UnusableAnswer_FailsTheClassification(string content)
    {
        var chat = new ScriptedChatProvider().Answers(content, finish: FinishReason.Length);
        var classifier = new ModelRequestClassifier(chat, Options(), Needs);

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.ClassificationFailed");
    }

    [Fact]
    public async Task ClassifyAsync_ProviderError_IsReturnedAsItIs()
    {
        var chat = new ScriptedChatProvider().Fails(AIErrors.RateLimitExceeded());
        var classifier = new ModelRequestClassifier(chat, Options(), Needs);

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.RateLimitExceeded");
    }

    [Fact]
    public async Task ClassifyAsync_BlankMessage_IsInvalidWithoutAnyCall()
    {
        var chat = new ScriptedChatProvider();
        var classifier = new ModelRequestClassifier(chat, Options(), Needs);

        var result = await classifier.ClassifyAsync(new ClassificationRequest { Message = " " });

        result.Error.Code.Should().Be("AI.InvalidRequest");
        chat.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ClassifyAsync_NoNeedsVocabulary_LeavesNeedsOutOfTheSchemaAndRefusesAnyNeed()
    {
        var chat = new ScriptedChatProvider()
            .Answers("""{"complexity":"simple","confidence":0.8}""")
            .Answers("""{"complexity":"simple","confidence":0.8,"needs":["code"]}""");
        var classifier = new ModelRequestClassifier(chat, Options(), []);

        var first = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hi" });
        var second = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hi" });

        var schema = JsonDocument.Parse(chat.Requests[0].ResponseSchema!.SchemaJson).RootElement;
        schema.GetProperty("properties").TryGetProperty("needs", out _).Should().BeFalse();
        chat.Requests[0].SystemPrompt.Should().NotContain("needs");
        first.Value.Needs.Should().BeEmpty();
        second.Error.Code.Should().Be("AI.ClassificationFailed");
    }

    [Fact]
    public void Constructor_InvalidOptionsOrNeeds_Throw()
    {
        var chat = new ScriptedChatProvider();

        var noModel = () => new ModelRequestClassifier(chat, new ModelRequestClassifierOptions(), Needs);
        var tooFewTokens = () => new ModelRequestClassifier(chat, Options(o => o.MaxTokens = 8), Needs);
        var repeated = () => new ModelRequestClassifier(chat, Options(), ["code", "code"]);
        var blank = () => new ModelRequestClassifier(chat, Options(), [" "]);

        noModel.Should().Throw<ArgumentException>().WithParameterName("options");
        tooFewTokens.Should().Throw<ArgumentException>().WithParameterName("options");
        repeated.Should().Throw<ArgumentException>().WithParameterName("needs");
        blank.Should().Throw<ArgumentException>().WithParameterName("needs");
    }
}
