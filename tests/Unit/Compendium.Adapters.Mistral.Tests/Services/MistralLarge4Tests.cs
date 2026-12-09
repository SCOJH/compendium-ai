// -----------------------------------------------------------------------
// <copyright file="MistralLarge4Tests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Mistral.Tests.TestSupport;

namespace Compendium.Adapters.Mistral.Tests.Services;

/// <summary>
/// Mistral Large 4, which <c>mistral-large-latest</c> names, reasons in every turn, at <c>high</c> when no effort is sent,
/// and its reasoning counts against <c>max_tokens</c>. Read as a plain model, a tool-enabled turn either ended on
/// <c>length</c> with nothing read, the reasoning having taken the whole room, or lost the answer parts written without a
/// <c>type</c>. The streams below follow Mistral's reasoning guide: lists of <c>thinking</c> chunks, a list carrying the
/// last of the thinking and the first of the answer, then strings; the call comes in <c>tool_calls</c>.
/// </summary>
public class MistralLarge4Tests
{
    private const string CallStream =
        "data: {\"id\":\"l1\",\"model\":\"mistral-large-latest\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":[{\"type\":\"thinking\",\"thinking\":[{\"type\":\"text\",\"text\":\"The member wants the morning brief; \"}]}]},\"finish_reason\":null}]}\n\n"
        + "data: {\"id\":\"l1\",\"model\":\"mistral-large-latest\",\"choices\":[{\"index\":0,\"delta\":{\"content\":[{\"type\":\"thinking\",\"thinking\":[{\"type\":\"text\",\"text\":\"the script gives the figures.\"}]}]},\"finish_reason\":null}]}\n\n"
        + "data: {\"id\":\"l1\",\"model\":\"mistral-large-latest\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"\",\"tool_calls\":[{\"id\":\"brief1aaa\",\"index\":0,\"function\":{\"name\":\"morning-figures\",\"arguments\":\"{\\\"day\\\":\\\"2026-12-09\\\"}\"}}]},\"finish_reason\":null}]}\n\n"
        + "data: {\"id\":\"l1\",\"model\":\"mistral-large-latest\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"\"},\"finish_reason\":\"tool_calls\"}],\"usage\":{\"prompt_tokens\":968,\"completion_tokens\":210,\"total_tokens\":1178}}\n\n"
        + "data: [DONE]\n\n";

    private const string AnswerStream =
        "data: {\"id\":\"l2\",\"model\":\"mistral-large-latest\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":[{\"type\":\"thinking\",\"thinking\":[{\"type\":\"text\",\"text\":\"Three figures to sum up.\"}]}]},\"finish_reason\":null}]}\n\n"
        + "data: {\"id\":\"l2\",\"model\":\"mistral-large-latest\",\"choices\":[{\"index\":0,\"delta\":{\"content\":[{\"type\":\"thinking\",\"thinking\":[]},{\"text\":\"Good morning: \"}]},\"finish_reason\":null}]}\n\n"
        + "data: {\"id\":\"l2\",\"model\":\"mistral-large-latest\",\"choices\":[{\"index\":0,\"delta\":{\"content\":[{\"type\":\"text\",\"text\":\"three files \"}]},\"finish_reason\":null}]}\n\n"
        + "data: {\"id\":\"l2\",\"model\":\"mistral-large-latest\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"to sign today.\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":1210,\"completion_tokens\":95,\"total_tokens\":1305}}\n\n"
        + "data: [DONE]\n\n";

    private static async Task<(List<CompletionChunk> Chunks, JsonDocument Body, RecordingLogger Log)> StreamAsync(
        string sse, CompletionRequest request)
    {
        var (httpClient, handler) = TestFactories.CreateHttpClient();
        var log = new RecordingLogger();
        var sut = new MistralAIProvider(httpClient, Options.Create(TestFactories.DefaultOptions()), log);
        string? body = null;
        handler.When(HttpMethod.Post, "*/chat/completions")
            .With(req =>
            {
                body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("text/event-stream", sse);
        var chunks = new List<CompletionChunk>();
        await foreach (var r in sut.StreamCompleteAsync(request, CancellationToken.None))
        {
            r.IsSuccess.Should().BeTrue(r.IsFailure ? r.Error.Message : null);
            chunks.Add(r.Value);
        }

        return (chunks, JsonDocument.Parse(body!), log);
    }

    private static CompletionRequest Ask(string model, int? maxTokens = 8192, ReasoningOptions? reasoning = null) =>
        TestFactories.SimpleCompletionRequest(model) with { MaxTokens = maxTokens, Reasoning = reasoning };

    [Fact]
    public async Task ATurnThatThinksThenCalls_ReturnsTheCall_AndNoThinkingAsAnswer()
    {
        var (chunks, _, _) = await StreamAsync(CallStream, Ask("mistral-large-latest"));

        string.Concat(chunks.Select(c => c.ContentDelta)).Should().BeEmpty("the thinking is never answer");
        chunks.Should().OnlyContain(c => c.ReasoningDelta == null);
        var last = chunks[^1];
        last.IsFinal.Should().BeTrue();
        last.FinishReason.Should().Be(FinishReason.ToolCall);
        last.ToolCalls.Should().ContainSingle();
        last.ToolCalls![0].Id.Should().Be("brief1aaa");
        last.ToolCalls[0].Name.Should().Be("morning-figures");
        last.ToolCalls[0].ArgumentsJson.Should().Be("""{"day":"2026-12-09"}""");
        last.Usage!.CompletionTokens.Should().Be(210);
    }

    [Fact]
    public async Task TheAnswerAfterTheToolsResult_ReadsWhole_ItsUntypedPartIncluded()
    {
        var (chunks, _, log) = await StreamAsync(AnswerStream, Ask("mistral-large-latest"));

        string.Concat(chunks.Select(c => c.ContentDelta)).Should().Be("Good morning: three files to sign today.");
        chunks.Should().OnlyContain(c => c.ReasoningDelta == null);
        chunks[^1].FinishReason.Should().Be(FinishReason.Stop);
        log.Entries.Should().BeEmpty("a known finish_reason is not logged");
    }

    [Fact]
    public async Task AskedFor_TheThinkingStreamsApart()
    {
        var (chunks, _, _) = await StreamAsync(AnswerStream, Ask("mistral-large-latest", reasoning: new ReasoningOptions()));

        string.Concat(chunks.Select(c => c.ReasoningDelta)).Should().Be("Three figures to sum up.");
        string.Concat(chunks.Select(c => c.ContentDelta)).Should().Be("Good morning: three files to sign today.");
    }

    [Theory]
    [InlineData("mistral-large-latest", 8192, 8192 + MistralAIProvider.AlwaysReasoningHeadroom)]
    [InlineData("mistral-large-4-0", 8192, 8192 + MistralAIProvider.AlwaysReasoningHeadroom)]
    [InlineData("MISTRAL-LARGE-LATEST", null, 4096 + MistralAIProvider.AlwaysReasoningHeadroom)]
    [InlineData("mistral-large-2512", 8192, 8192)]
    [InlineData("mistral-small-latest", 8192, 8192)]
    [InlineData("magistral-medium-latest", 8192, 8192)]
    public async Task TheReasoningHasItsRoomOnTopOfTheAnswers_ForTheModelThatAlwaysReasonsOnly(string model, int? asked, int sent)
    {
        var (_, body, _) = await StreamAsync(AnswerStream, Ask(model, asked));

        body.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(sent);
        body.RootElement.TryGetProperty("reasoning_effort", out _).Should().BeFalse("no effort is sent unless asked: Mistral's default stands");
    }

    [Fact]
    public async Task ABudgetForTheReasoning_IsTheRoomItGets()
    {
        var (_, body, _) = await StreamAsync(AnswerStream, Ask("mistral-large-latest", 8192, new ReasoningOptions { BudgetTokens = 2_000 }));

        body.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(10_192);
    }

    [Theory]
    [InlineData("mistral-large-latest")]
    [InlineData("mistral-small-latest")]
    [InlineData("zai-glm-5-3")]
    public async Task AFinishReasonReadAsOther_IsLoggedWithTheValueSent(string model)
    {
        var sse = AnswerStream.Replace("\"finish_reason\":\"stop\"", "\"finish_reason\":\"reasoning_overflow\"", StringComparison.Ordinal);

        var (chunks, _, log) = await StreamAsync(sse, Ask(model));

        chunks[^1].FinishReason.Should().Be(FinishReason.Other);
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning)
            .Which.Message.Should().Contain("reasoning_overflow").And.Contain(model);
    }

    [Fact]
    public async Task AResponseFinishedAsOther_IsLoggedWithTheValueSent()
    {
        var (httpClient, handler) = TestFactories.CreateHttpClient();
        var log = new RecordingLogger();
        var sut = new MistralAIProvider(httpClient, Options.Create(TestFactories.DefaultOptions()), log);
        handler.When(HttpMethod.Post, "*/chat/completions").Respond("application/json", """
            {"id":"r","model":"mistral-large-latest","choices":[{"index":0,"finish_reason":"error","message":{"role":"assistant","content":""}}]}
            """);

        var result = await sut.CompleteAsync(Ask("mistral-large-latest"), CancellationToken.None);

        result.Value.FinishReason.Should().Be(FinishReason.Other);
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Which.Message.Should().Contain("finish_reason error");
    }

    private sealed class RecordingLogger : ILogger<MistralAIProvider>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }
}
