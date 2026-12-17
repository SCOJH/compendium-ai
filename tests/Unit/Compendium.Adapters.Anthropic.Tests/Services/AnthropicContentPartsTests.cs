// -----------------------------------------------------------------------
// <copyright file="AnthropicContentPartsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Anthropic.Tests.TestSupport;

namespace Compendium.Adapters.Anthropic.Tests.Services;

/// <summary>
/// <see cref="Message.Parts"/> on the Messages API: <c>image</c> and <c>document</c> blocks in the shapes the API documents
/// (https://platform.claude.com/docs/en/build-with-claude/vision and .../pdf-support, read 2026-12-16), a refusal for what it
/// does not read, and a text request that does not move a byte.
/// </summary>
public class AnthropicContentPartsTests
{
    private const string Reply =
        """{"id":"m1","type":"message","role":"assistant","model":"claude-sonnet-4-5","content":[{"type":"text","text":"A cat."}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1}}""";

    /// <summary>The first bytes of a PNG.</summary>
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>A scanned PDF: a page that is an image, with no text layer to extract.</summary>
    private static readonly byte[] ScannedPdf = "%PDF-1.4\n1 0 obj<</Type/XObject/Subtype/Image>>endobj\n%%EOF"u8.ToArray();

    /// <summary>
    /// The body the adapter put on the wire for this text conversation before <see cref="Message.Parts"/> existed
    /// (origin/main 9cb1289), byte for byte.
    /// </summary>
    private const string TextConversationGolden =
        """{"model":"claude-sonnet-4-5","messages":[{"role":"user","content":"Hi"},{"role":"assistant","content":"Yes?"},{"role":"user","content":"Describe a cat."}],"max_tokens":256,"system":[{"type":"text","text":"Be brief.\nAnswer in French."}],"stop_sequences":["END"],"metadata":{"user_id":"u-1"}}""";

    /// <summary>A user message with an image, as the Messages API documents it: a <c>base64</c> source after the text.</summary>
    private const string ImageMessageFixture =
        """{"role":"user","content":[{"type":"text","text":"What is in this image?"},{"type":"image","source":{"type":"base64","media_type":"image/png","data":"iVBORw0KGgo="}}]}""";

    /// <summary>A user message with a PDF, as the Messages API documents it: a <c>document</c> block with a <c>base64</c> source.</summary>
    private const string DocumentMessageFixture =
        """{"role":"user","content":[{"type":"text","text":"Summarise this invoice."},{"type":"document","source":{"type":"base64","media_type":"application/pdf","data":"JVBERi0xLjQKMSAwIG9iajw8L1R5cGUvWE9iamVjdC9TdWJ0eXBlL0ltYWdlPj5lbmRvYmoKJSVFT0Y="}}]}""";

    /// <summary>An image by URL, then a text part between two parts, as the Messages API documents a <c>url</c> source.</summary>
    private const string UrlAndTextFixture =
        """{"role":"user","content":[{"type":"image","source":{"type":"url","url":"https://example.com/cat.jpg"}},{"type":"text","text":"and this one:"},{"type":"image","source":{"type":"base64","media_type":"image/webp","data":"iVBORw0KGgo="}}]}""";

    [Fact]
    public async Task CompleteAsync_ATextConversation_IsTheSameOnTheWireAsBefore()
    {
        var (sut, handler) = Create();
        var body = Capture(handler, "application/json", Reply);
        var request = new CompletionRequest
        {
            Model = "claude-sonnet-4-5",
            SystemPrompt = "Be brief.",
            Messages = new List<Message>
            {
                Message.System("Answer in French."),
                Message.User("Hi"),
                Message.Assistant("Yes?"),
                Message.User("Describe a cat."),
            },
            MaxTokens = 256,
            StopSequences = new[] { "END" },
            UserId = "u-1",
        };

        var result = await sut.CompleteAsync(request);

        result.IsSuccess.Should().BeTrue();
        body().Should().Be(TextConversationGolden);
    }

    [Fact]
    public async Task CompleteAsync_AnEmptyPartList_IsTheTextMessage()
    {
        var (sut, handler) = Create();
        var body = Capture(handler, "application/json", Reply);

        await sut.CompleteAsync(Request(Message.User("Hello", Array.Empty<ContentPart>())));

        Messages(body()).Should().Be("""[{"role":"user","content":"Hello"}]""");
    }

    [Fact]
    public async Task CompleteAsync_WithAnImage_SendsAnImageBlockAfterTheText()
    {
        var (sut, handler) = Create();
        var body = Capture(handler, "application/json", Reply);

        var result = await sut.CompleteAsync(Request(Message.User("What is in this image?", ImagePart.FromBytes("image/png", Png))));

        result.IsSuccess.Should().BeTrue();
        result.Value.Content.Should().Be("A cat.");
        Messages(body()).Should().Be($"[{ImageMessageFixture}]");
    }

    [Fact]
    public async Task CompleteAsync_WithAScannedPdf_SendsTheDocumentItselfNotItsText()
    {
        var (sut, handler) = Create();
        var body = Capture(handler, "application/json", Reply);

        var result = await sut.CompleteAsync(Request(Message.User("Summarise this invoice.", new DocumentPart(DocumentPart.Pdf, ScannedPdf))));

        result.IsSuccess.Should().BeTrue();
        Messages(body()).Should().Be($"[{DocumentMessageFixture}]");
        body().Should().NotContain("%PDF", "the PDF goes as a document block, never as text");
    }

    [Fact]
    public async Task StreamCompleteAsync_WithAnImageUrlAndATextPart_SendsThemInTheirOrder()
    {
        var (sut, handler) = Create();
        var body = Capture(handler, "text/event-stream", "data: {\"type\":\"message_stop\"}\n");
        var message = Message.User(
            string.Empty,
            ImagePart.FromUrl("image/jpeg", new Uri("https://example.com/cat.jpg")),
            new TextPart("and this one:"),
            ImagePart.FromBytes("IMAGE/WEBP", Png));

        await foreach (var _ in sut.StreamCompleteAsync(Request(message)))
        {
        }

        Messages(body()).Should().Be($"[{UrlAndTextFixture}]");
    }

    public static TheoryData<string, Message> Unsupported() => new()
    {
        { "an image type the API does not read", Message.User("x", ImagePart.FromBytes("image/bmp", Png)) },
        { "an image with neither bytes nor URL", Message.User("x", new ImagePart("image/png")) },
        { "a document that is not a PDF", Message.User("x", new DocumentPart("application/vnd.openxmlformats-officedocument.wordprocessingml.document", Png)) },
        { "a part on an assistant message", new Message { Role = MessageRole.Assistant, Content = "x", Parts = new ContentPart[] { ImagePart.FromBytes("image/png", Png) } } },
        { "a part of an unknown kind", Message.User("x", new UnknownPart()) },
    };

    [Theory]
    [MemberData(nameof(Unsupported))]
    public async Task CompleteAsync_WithAPartTheApiDoesNotRead_IsRefusedBeforeAnyRequest(string because, Message message)
    {
        var (sut, handler) = Create();
        var body = Capture(handler, "application/json", Reply);

        var result = await sut.CompleteAsync(Request(message));

        result.IsFailure.Should().BeTrue(because);
        result.Error.Code.Should().Be("AI.UnsupportedContent");
        body().Should().BeNull("the part is refused, never dropped");
    }

    [Fact]
    public async Task StreamCompleteAsync_WithAPartTheApiDoesNotRead_EndsWithOneFailureBeforeAnyRequest()
    {
        var (sut, handler) = Create();
        var body = Capture(handler, "text/event-stream", "data: {\"type\":\"message_stop\"}\n");

        var chunks = new List<Result<CompletionChunk>>();
        await foreach (var chunk in sut.StreamCompleteAsync(Request(Message.User("x", ImagePart.FromBytes("image/tiff", Png)))))
        {
            chunks.Add(chunk);
        }

        chunks.Should().ContainSingle().Which.Error.Code.Should().Be("AI.UnsupportedContent");
        body().Should().BeNull();
    }

    [Fact]
    public async Task ListModelsAsync_ReadsTheModalitiesFromTheCapabilities()
    {
        var (sut, handler) = Create();
        handler.When(HttpMethod.Get, "*/v1/models").Respond("application/json", """
            {
              "data": [
                { "type": "model", "id": "claude-sonnet-4-5", "display_name": "Claude Sonnet 4.5", "created_at": "2025-09-29T00:00:00Z",
                  "capabilities": { "image_input": { "supported": true }, "pdf_input": { "supported": true }, "citations": { "supported": true } } },
                { "type": "model", "id": "claude-text-only", "display_name": "Text only", "created_at": "2025-09-29T00:00:00Z",
                  "capabilities": { "image_input": { "supported": false }, "pdf_input": { "supported": false } } },
                { "type": "model", "id": "claude-unsaid", "display_name": "Unsaid", "created_at": "2025-09-29T00:00:00Z" }
              ],
              "has_more": false, "first_id": "claude-sonnet-4-5", "last_id": "claude-unsaid"
            }
            """);

        var result = await sut.ListModelsAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value.Select(m => m.InputModalities).Should().Equal(
            Modalities.Text | Modalities.Image | Modalities.Pdf,
            Modalities.Text,
            null);
        result.Value[0].Reads(Modalities.Pdf | Modalities.Image).Should().BeTrue();
        result.Value[1].Reads(Modalities.Image).Should().BeFalse();
        result.Value[2].Reads(Modalities.Text).Should().BeTrue();
    }

    private static CompletionRequest Request(Message message) => new()
    {
        Model = "claude-sonnet-4-5",
        Messages = new List<Message> { message },
    };

    private static string Messages(string? body) =>
        JsonDocument.Parse(body!).RootElement.GetProperty("messages").GetRawText();

    private static (AnthropicAIProvider Provider, MockHttpMessageHandler Handler) Create()
    {
        var (httpClient, handler) = TestFactories.CreateHttpClient();
        return (TestFactories.CreateProvider(httpClient), handler);
    }

    private static Func<string?> Capture(MockHttpMessageHandler handler, string mediaType, string response)
    {
        string? body = null;
        handler.When(HttpMethod.Post, "*/v1/messages")
            .With(req => { body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult(); return true; })
            .Respond(mediaType, response);
        return () => body;
    }

    private sealed record UnknownPart : ContentPart;
}
