// -----------------------------------------------------------------------
// <copyright file="MistralContentPartsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Mistral.Tests.TestSupport;
using Compendium.Adapters.Mistral.Vision;

namespace Compendium.Adapters.Mistral.Tests.Services;

/// <summary>
/// <see cref="Message.Parts"/> on Mistral's chat completions: <c>image_url</c> and <c>document_url</c> chunks in the shapes
/// Mistral documents (https://docs.mistral.ai/openapi.yaml, <c>ImageURLChunk</c> and <c>DocumentURLChunk</c>; Document QnA
/// for a base64 PDF, read 2026-12-16), a refusal for what the model does not read, and a text request that does not move a
/// byte (the goldens of <see cref="MistralNonGlmGoldenTests"/> stay as they are).
/// </summary>
public class MistralContentPartsTests
{
    private const string Reply =
        """{"id":"c1","model":"mistral-medium-latest","created":1790000000,"choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"A cat."}}],"usage":{"prompt_tokens":10,"completion_tokens":2,"total_tokens":12}}""";

    /// <summary>The first bytes of a PNG.</summary>
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>A scanned PDF: a page that is an image, with no text layer to extract.</summary>
    private static readonly byte[] ScannedPdf = "%PDF-1.4\n1 0 obj<</Type/XObject/Subtype/Image>>endobj\n%%EOF"u8.ToArray();

    /// <summary>A user message with an image: an <c>image_url</c> chunk holding a data URI, after the text.</summary>
    private const string ImageMessageFixture =
        """{"role":"user","content":[{"type":"text","text":"What is in this image?"},{"type":"image_url","image_url":{"url":"data:image/png;base64,iVBORw0KGgo="}}]}""";

    /// <summary>A user message with a PDF: a <c>document_url</c> chunk holding a <c>data:application/pdf;base64,</c> URI.</summary>
    private const string DocumentMessageFixture =
        """{"role":"user","content":[{"type":"text","text":"Summarise this invoice."},{"type":"document_url","document_url":"data:application/pdf;base64,JVBERi0xLjQKMSAwIG9iajw8L1R5cGUvWE9iamVjdC9TdWJ0eXBlL0ltYWdlPj5lbmRvYmoKJSVFT0Y="}]}""";

    /// <summary>An image by URL, then a text part between two parts.</summary>
    private const string UrlAndTextFixture =
        """{"role":"user","content":[{"type":"image_url","image_url":{"url":"https://example.com/cat.jpg"}},{"type":"text","text":"and this one:"},{"type":"image_url","image_url":{"url":"data:image/webp;base64,iVBORw0KGgo="}}]}""";

    [Fact]
    public async Task CompleteAsync_WithAnImage_SendsAnImageUrlChunkAfterTheText()
    {
        var (sut, body) = Create("application/json", Reply);

        var result = await sut.CompleteAsync(Request("mistral-medium-latest", Message.User("What is in this image?", ImagePart.FromBytes("image/png", Png))));

        result.IsSuccess.Should().BeTrue();
        result.Value.Content.Should().Be("A cat.");
        Messages(body()).Should().Be($"[{ImageMessageFixture}]");
    }

    [Theory]
    [InlineData("mistral-small-latest")]
    [InlineData("codestral-latest")]
    public async Task CompleteAsync_WithAScannedPdf_SendsTheDocumentItselfNotItsText(string model)
    {
        var (sut, body) = Create("application/json", Reply);

        var result = await sut.CompleteAsync(Request(model, Message.User("Summarise this invoice.", new DocumentPart(DocumentPart.Pdf, ScannedPdf))));

        result.IsSuccess.Should().BeTrue("every Mistral chat model reads a document_url");
        Messages(body()).Should().Be($"[{DocumentMessageFixture}]");
    }

    [Fact]
    public async Task StreamCompleteAsync_WithAnImageUrlAndATextPart_SendsThemInTheirOrder()
    {
        var (sut, body) = Create("text/event-stream", "data: [DONE]\n\n");
        var message = Message.User(
            string.Empty,
            ImagePart.FromUrl("image/jpeg", new Uri("https://example.com/cat.jpg")),
            new TextPart("and this one:"),
            ImagePart.FromBytes("IMAGE/WEBP", Png));

        await foreach (var _ in sut.StreamCompleteAsync(Request("pixtral-large-latest", message)))
        {
        }

        Messages(body()).Should().Be($"[{UrlAndTextFixture}]");
    }

    [Fact]
    public async Task CompleteAsync_WithPartsAndTheImagesKey_AppendsTheKeyImagesAfterTheParts()
    {
        var (sut, body) = Create("application/json", Reply);
        var request = Request("mistral-medium-latest", Message.User("What is in this image?", ImagePart.FromBytes("image/png", Png)))
            .WithImages("https://example.com/dog.jpg");

        await sut.CompleteAsync(request);

        Messages(body()).Should().Be(
            """[{"role":"user","content":[{"type":"text","text":"What is in this image?"},{"type":"image_url","image_url":{"url":"data:image/png;base64,iVBORw0KGgo="}},{"type":"image_url","image_url":{"url":"https://example.com/dog.jpg"}}]}]""");
    }

    [Theory]
    [InlineData("codestral-latest")]
    [InlineData("open-mistral-nemo")]
    [InlineData("mistral-large-2411")]
    [InlineData("zai-glm-5-3")]
    public async Task CompleteAsync_WithAnImageForAModelThatReadsNone_IsRefusedBeforeAnyRequest(string model)
    {
        var (sut, body) = Create("application/json", Reply);

        var result = await sut.CompleteAsync(Request(model, Message.User("What is in this image?", ImagePart.FromBytes("image/png", Png))));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.UnsupportedContent");
        result.Error.Message.Should().Contain(model);
        body().Should().BeNull("the image is refused, never dropped");
    }

    public static TheoryData<string, Message> Unsupported() => new()
    {
        { "an image type Mistral does not read", Message.User("x", ImagePart.FromBytes("image/bmp", Png)) },
        { "an image with neither bytes nor URL", Message.User("x", new ImagePart("image/png")) },
        { "a document that is not a PDF", Message.User("x", new DocumentPart("text/csv", Png)) },
        { "a part on a tool message", new Message { Role = MessageRole.Tool, Content = "x", ToolCallId = "t1", Parts = new ContentPart[] { ImagePart.FromBytes("image/png", Png) } } },
        { "a part of an unknown kind", Message.User("x", new UnknownPart()) },
    };

    [Theory]
    [MemberData(nameof(Unsupported))]
    public async Task CompleteAsync_WithAPartMistralDoesNotRead_IsRefusedBeforeAnyRequest(string because, Message message)
    {
        var (sut, body) = Create("application/json", Reply);

        var result = await sut.CompleteAsync(Request("mistral-medium-latest", message));

        result.IsFailure.Should().BeTrue(because);
        result.Error.Code.Should().Be("AI.UnsupportedContent");
        body().Should().BeNull();
    }

    [Fact]
    public async Task StreamCompleteAsync_WithAnImageForAModelThatReadsNone_EndsWithOneFailureBeforeAnyRequest()
    {
        var (sut, body) = Create("text/event-stream", "data: [DONE]\n\n");

        var chunks = new List<Result<CompletionChunk>>();
        await foreach (var chunk in sut.StreamCompleteAsync(Request("codestral-latest", Message.User("x", ImagePart.FromBytes("image/png", Png)))))
        {
            chunks.Add(chunk);
        }

        chunks.Should().ContainSingle().Which.Error.Code.Should().Be("AI.UnsupportedContent");
        body().Should().BeNull();
    }

    [Fact]
    public async Task ListModelsAsync_ReadsTheModalitiesFromTheCapabilities()
    {
        var (httpClient, handler) = TestFactories.CreateHttpClient();
        var sut = TestFactories.CreateProvider(httpClient);
        handler.When(HttpMethod.Get, "*/models").Respond("application/json", """
            {
              "object": "list",
              "data": [
                { "id": "mistral-medium-2508", "object": "model", "created": 1754524800, "owned_by": "mistralai",
                  "capabilities": { "completion_chat": true, "function_calling": true, "completion_fim": false, "fine_tuning": true,
                                    "vision": true, "ocr": false, "classification": false, "moderation": false, "audio": false } },
                { "id": "codestral-2508", "object": "model", "created": 1754524800, "owned_by": "mistralai",
                  "capabilities": { "completion_chat": true, "function_calling": true, "completion_fim": true, "vision": false } },
                { "id": "mistral-embed", "object": "model", "created": 1754524800, "owned_by": "mistralai",
                  "capabilities": { "completion_chat": false, "embedding": true, "vision": false } },
                { "id": "my-model", "object": "model", "created": 1754524800, "owned_by": "mistralai" }
              ]
            }
            """);

        var result = await sut.ListModelsAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value.Select(m => m.InputModalities).Should().Equal(
            Modalities.Text | Modalities.Image | Modalities.Pdf,
            Modalities.Text | Modalities.Pdf,
            Modalities.Text,
            null);
        result.Value[0].SupportsVision.Should().BeTrue();
        result.Value[1].Reads(Modalities.Image).Should().BeFalse();
    }

    private static CompletionRequest Request(string model, Message message) => new()
    {
        Model = model,
        Messages = new List<Message> { message },
    };

    private static string Messages(string? body) =>
        JsonDocument.Parse(body!).RootElement.GetProperty("messages").GetRawText();

    private static (MistralAIProvider Sut, Func<string?> Body) Create(string mediaType, string reply)
    {
        var (httpClient, handler) = TestFactories.CreateHttpClient();
        var sut = TestFactories.CreateProvider(httpClient);
        string? body = null;
        handler.When(HttpMethod.Post, "*/chat/completions")
            .With(req => { body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult(); return true; })
            .Respond(mediaType, reply);
        return (sut, () => body);
    }

    private sealed record UnknownPart : ContentPart;
}
