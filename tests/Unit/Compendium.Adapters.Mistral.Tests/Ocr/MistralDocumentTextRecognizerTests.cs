// -----------------------------------------------------------------------
// <copyright file="MistralDocumentTextRecognizerTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;
using Compendium.Adapters.Mistral.Http;
using Compendium.Adapters.Mistral.Tests.TestSupport;

namespace Compendium.Adapters.Mistral.Tests.Ocr;

/// <summary>
/// <see cref="MistralDocumentTextRecognizer"/> against a simulated Mistral <c>/v1/ocr</c>. The answers in
/// <c>Ocr/Recorded</c> follow the shape of Mistral's OCR API reference (docs.mistral.ai, <c>POST /v1/ocr</c>):
/// <c>{pages: [{index, markdown, images, dimensions}], model, document_annotation, usage_info: {pages_processed,
/// doc_size_bytes}}</c>; <c>scanned-3-pages.pdf</c> is a PDF of three pages that are images only, with no text layer.
/// </summary>
public class MistralDocumentTextRecognizerTests
{
    private const string BaseUrl = "https://api.mistral.test";
    private const string OcrUrl = BaseUrl + "/v1/ocr";
    private const string ApiKey = "mistral-ocr-test-key-do-not-log";

    private static readonly byte[] ScannedPdf = Recorded("scanned-3-pages.pdf");

    [Fact]
    public async Task RecognizeAsync_AScannedPdfOfThreePages_ReturnsThreePagesOfText()
    {
        var (sut, handler, _) = Create();
        var bodies = Capture(handler, Answer(RecordedText("ocr-3-pages.json")));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Pages.Select(p => p.Index).Should().Equal(0, 1, 2);
        result.Value.Pages[0].Markdown.Should().StartWith("# Rapport d'inspection");
        result.Value.Pages[1].Markdown.Should().Contain("| A1 | 18,5 °C | 42 % |", "a table stays a Markdown table");
        result.Value.Pages[2].Markdown.Should().Contain("Signature : J. Martin");
        result.Value.Model.Should().Be("mistral-ocr-2512");
        var body = JsonDocument.Parse(bodies.Single()).RootElement;
        body.EnumerateObject().Select(p => p.Name).Should().Equal("model", "document", "include_image_base64");
        body.GetProperty("model").GetString().Should().Be("mistral-ocr-latest");
        body.GetProperty("include_image_base64").GetBoolean().Should().BeFalse();
        body.GetProperty("document").EnumerateObject().Select(p => p.Name).Should().Equal("type", "document_url");
        body.GetProperty("document").GetProperty("type").GetString().Should().Be("document_url");
        body.GetProperty("document").GetProperty("document_url").GetString().Should().Be(
            "data:application/pdf;base64," + Convert.ToBase64String(ScannedPdf));
    }

    [Fact]
    public async Task RecognizeAsync_TheUsage_IsThePagesMistralProcessed()
    {
        var (sut, handler, _) = Create();
        Capture(handler, Answer(RecordedText("ocr-3-pages.json")));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Value.Usage.Pages.Should().Be(3);
        result.Value.Usage.DocumentBytes.Should().Be(2282);
    }

    [Theory]
    [InlineData("""{"pages":[{"index":0,"markdown":"a"},{"index":1,"markdown":"b"}],"model":"m"}""")]
    [InlineData("""{"pages":[{"index":0,"markdown":"a"},{"index":1,"markdown":"b"}],"model":"m","usage_info":{"pages_processed":0}}""")]
    public async Task RecognizeAsync_WhenMistralDoesNotSayTheUsage_ItIsThePagesRead(string answer)
    {
        var (sut, handler, _) = Create();
        Capture(handler, Answer(answer));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Value.Usage.Pages.Should().Be(2, "a recognition that read pages never reports zero");
        result.Value.Usage.DocumentBytes.Should().BeNull();
    }

    [Fact]
    public async Task RecognizeAsync_PagesComeBackInPageOrder_AndABlankPageIsEmpty()
    {
        var (sut, handler, _) = Create();
        Capture(handler, Answer("""{"pages":[{"index":2,"markdown":"c"},{"index":0,"markdown":"a"},{"index":1}]}"""));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Value.Pages.Select(p => (p.Index, p.Markdown)).Should().Equal((0, "a"), (1, ""), (2, "c"));
    }

    [Fact]
    public async Task RecognizeAsync_AnImage_GoesAsImageUrl()
    {
        var (sut, handler, _) = Create();
        var bodies = Capture(handler, Answer(RecordedText("ocr-image.json")));
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };

        var result = await sut.RecognizeAsync(
            new DocumentRecognitionRequest { Content = png, MediaType = "Image/PNG" },
            CancellationToken.None);

        result.Value.Pages.Should().ContainSingle().Which.Markdown.Should().Contain("1 284,00 €");
        result.Value.Usage.Pages.Should().Be(1);
        var document = JsonDocument.Parse(bodies.Single()).RootElement.GetProperty("document");
        document.GetProperty("type").GetString().Should().Be("image_url");
        document.GetProperty("image_url").GetString().Should().Be("data:image/png;base64," + Convert.ToBase64String(png));
        document.TryGetProperty("document_url", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("application/vnd.openxmlformats-officedocument.presentationml.presentation")]
    [InlineData("application/pdf; name=scan.pdf")]
    public async Task RecognizeAsync_AnOfficeDocumentOrAPdf_GoesAsDocumentUrl(string mediaType)
    {
        var (sut, handler, _) = Create();
        var bodies = Capture(handler, Answer(RecordedText("ocr-image.json")));

        await sut.RecognizeAsync(new DocumentRecognitionRequest { Content = new byte[] { 1 }, MediaType = mediaType }, CancellationToken.None);

        var document = JsonDocument.Parse(bodies.Single()).RootElement.GetProperty("document");
        document.GetProperty("type").GetString().Should().Be("document_url");
        document.GetProperty("document_url").GetString().Should().Be($"data:{mediaType.Split(';')[0]};base64,AQ==");
    }

    [Fact]
    public async Task RecognizeAsync_ThePagesAsked_AreSent_AndTheCallsModelWins()
    {
        var (sut, handler, _) = Create(o => o.Model = "mistral-ocr-2505");
        var bodies = Capture(handler, Answer("""{"pages":[{"index":0,"markdown":"a"},{"index":2,"markdown":"c"}]}"""));

        var result = await sut.RecognizeAsync(Pdf() with { Pages = [2, 0], Model = "mistral-ocr-2512" }, CancellationToken.None);

        result.Value.Pages.Select(p => p.Index).Should().Equal(0, 2);
        var body = JsonDocument.Parse(bodies.Single()).RootElement;
        body.GetProperty("pages").EnumerateArray().Select(p => p.GetInt32()).Should().Equal(2, 0);
        body.GetProperty("model").GetString().Should().Be("mistral-ocr-2512");
    }

    [Fact]
    public async Task RecognizeAsync_ABlankModel_IsTheOptions()
    {
        var (sut, handler, _) = Create(o => o.Model = "mistral-ocr-2505");
        var bodies = Capture(handler, Answer(RecordedText("ocr-image.json")));

        await sut.RecognizeAsync(Pdf() with { Model = " " }, CancellationToken.None);

        JsonDocument.Parse(bodies.Single()).RootElement.GetProperty("model").GetString().Should().Be("mistral-ocr-2505");
    }

    [Theory]
    [InlineData("""{"pages":[{"index":0,"markdown":"a"},{"index":2,"markdown":"c"}]}""", "0, 2", "0, 1, 2")]
    [InlineData("""{"pages":[{"index":0,"markdown":"a"},{"index":1,"markdown":"b"},{"index":2,"markdown":"c"},{"index":3,"markdown":"d"}]}""", "0, 1, 2, 3", "0, 1, 2")]
    public async Task RecognizeAsync_AnAnswerWithoutExactlyThePagesAsked_Fails(string answer, string answered, string asked)
    {
        var (sut, handler, _) = Create();
        Capture(handler, Answer(answer));

        var result = await sut.RecognizeAsync(Pdf() with { Pages = [0, 1, 2] }, CancellationToken.None);

        result.Error.Code.Should().Be("AI.DocumentRecognitionFailed");
        result.Error.Message.Should().Contain($"pages {answered} for pages {asked} asked");
    }

    [Theory]
    [InlineData("""{"pages":[]}""", "without pages")]
    [InlineData("""{"model":"m"}""", "without pages")]
    [InlineData("""{"pages":[{"index":0,"markdown":"a"},{"index":0,"markdown":"b"}]}""", "page 0 twice")]
    [InlineData("""{"pages":[{"index":-1,"markdown":"a"}]}""", "page -1 twice or out of the document")]
    [InlineData("null", "empty body")]
    [InlineData("{not json", "unreadable body")]
    public async Task RecognizeAsync_AnAnswerThatCannotBeRead_Fails(string answer, string reason)
    {
        var (sut, handler, _) = Create();
        Capture(handler, Answer(answer));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.DocumentRecognitionFailed");
        result.Error.Message.Should().Contain(reason);
    }

    [Fact]
    public async Task RecognizeAsync_AnInvalidKey_IsInvalidApiKey()
    {
        var (sut, handler, _) = Create();
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ => Json(HttpStatusCode.Unauthorized, """{"message":"Unauthorized","request_id":"r1"}"""));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.InvalidApiKey");
    }

    [Fact]
    public async Task RecognizeAsync_NoCreditLeft_IsInsufficientCredits()
    {
        var (sut, handler, _) = Create();
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ => Json(
            HttpStatusCode.PaymentRequired,
            """{"object":"error","message":"No active subscription or credits left","type":"payment_required","code":"3301"}"""));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.InsufficientCredits");
    }

    [Fact]
    public async Task RecognizeAsync_TheQuotaExceeded_IsRateLimitExceeded_WithItsRetryAfter()
    {
        var (sut, handler, _) = Create();
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ =>
        {
            var response = Json(HttpStatusCode.TooManyRequests, """{"message":"Requests rate limit exceeded"}""");
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(42));
            return response;
        });

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.RateLimitExceeded");
        result.Error.Message.Should().Contain("Retry after 42 seconds");
    }

    [Fact]
    public async Task RecognizeAsync_TheQuotaExceeded_WithARetryAfterDate_OrNone_IsRateLimitExceeded()
    {
        var (sut, handler, _) = Create();
        var answers = new Queue<HttpResponseMessage>();
        var dated = Json(HttpStatusCode.TooManyRequests, "{}");
        dated.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(5));
        var past = Json(HttpStatusCode.TooManyRequests, "{}");
        past.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(-5));
        answers.Enqueue(dated);
        answers.Enqueue(past);
        answers.Enqueue(Json(HttpStatusCode.TooManyRequests, ""));
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ => answers.Dequeue());

        var results = new List<Result<RecognizedDocument>>();
        for (var i = 0; i < 3; i++)
        {
            results.Add(await sut.RecognizeAsync(Pdf(), CancellationToken.None));
        }

        results.Select(r => r.Error.Code).Should().AllBe("AI.RateLimitExceeded");
        results[0].Error.Message.Should().Contain("Retry after");
        results[1].Error.Message.Should().Contain("try again later");
        results[2].Error.Message.Should().Contain("try again later");
    }

    [Fact]
    public async Task RecognizeAsync_AnUnknownModel_IsModelNotFound()
    {
        var (sut, handler, _) = Create();
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ => Json(HttpStatusCode.NotFound, """{"message":"Invalid model"}"""));

        var result = await sut.RecognizeAsync(Pdf() with { Model = "mistral-ocr-9999" }, CancellationToken.None);

        result.Error.Code.Should().Be("AI.ModelNotFound");
        result.Error.Message.Should().Contain("mistral-ocr-9999");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, """{"object":"error","message":"Internal error","type":"internal","code":"5000"}""", "Mistral answered 500 Internal Server Error: Internal error")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"Bad document","code":"bad"}}""", "Mistral answered 400 Bad Request: Bad document")]
    [InlineData(HttpStatusCode.BadRequest, """{"message":{"detail":"Document too large"}}""", "Mistral answered 400 Bad Request: Document too large")]
    [InlineData(HttpStatusCode.BadRequest, """{"message":{"other":"x"}}""", "Mistral answered 400 Bad Request.")]
    [InlineData(HttpStatusCode.BadRequest, """{"message":{"detail":42}}""", "Mistral answered 400 Bad Request.")]
    [InlineData(HttpStatusCode.BadRequest, """{"message":42}""", "Mistral answered 400 Bad Request.")]
    [InlineData(HttpStatusCode.BadGateway, "<html>bad gateway</html>", "Mistral answered 502 Bad Gateway.")]
    [InlineData(HttpStatusCode.BadGateway, "", "Mistral answered 502 Bad Gateway.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, """{"message":{"detail":[{"loc":["body","pages",0],"msg":"must be positive"},{"msg":"no loc"},{"loc":"x"},7]}}""", "body.pages.0: must be positive; no loc")]
    public async Task RecognizeAsync_AnotherError_IsDocumentRecognitionFailed_WithMistralsMessage(
        HttpStatusCode status, string body, string message)
    {
        var (sut, handler, _) = Create();
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ => Json(status, body));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.DocumentRecognitionFailed");
        result.Error.Message.Should().Contain(message);
    }

    [Fact]
    public async Task RecognizeAsync_ALongErrorMessage_IsCut()
    {
        var (sut, handler, _) = Create();
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ => Json(
            HttpStatusCode.BadRequest, JsonSerializer.Serialize(new { message = new string('x', 1000) })));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Error.Message.Should().Contain(new string('x', 300) + "…").And.NotContain(new string('x', 301));
    }

    [Fact]
    public async Task RecognizeAsync_ATimeout_IsTimeout_AndATransportError_IsDocumentRecognitionFailed()
    {
        var (sut, handler, _) = Create(o => o.TimeoutSeconds = 7);
        var thrown = new Queue<Exception>([new TaskCanceledException("timeout"), new HttpRequestException("connection refused")]);
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ => throw thrown.Dequeue());

        var timedOut = await sut.RecognizeAsync(Pdf(), CancellationToken.None);
        var refused = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        timedOut.Error.Code.Should().Be("AI.Timeout");
        timedOut.Error.Message.Should().Contain("7 seconds");
        refused.Error.Code.Should().Be("AI.DocumentRecognitionFailed");
        refused.Error.Message.Should().Contain("connection refused");
    }

    [Fact]
    public async Task RecognizeAsync_TheCallersCancellation_Throws()
    {
        var (sut, handler, _) = Create();
        using var cts = new CancellationTokenSource();
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ =>
        {
            cts.Cancel();
            throw new TaskCanceledException();
        });

        var act = () => sut.RecognizeAsync(Pdf(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task RecognizeAsync_SendsTheKeyAsBearer_AndAPinnedV1BaseUrl_IsNotDoubled()
    {
        var (sut, handler, _) = Create(o =>
        {
            o.ApiKey = ApiKey + "\n";
            o.BaseUrl = BaseUrl + "/v1/";
        });
        string? authorization = null;
        handler.When(HttpMethod.Post, OcrUrl).Respond(request =>
        {
            authorization = request.Headers.Authorization?.ToString();
            return Json(HttpStatusCode.OK, RecordedText("ocr-image.json"));
        });

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        authorization.Should().Be($"Bearer {ApiKey}", "a key read from a file with its newline is trimmed");
    }

    [Fact]
    public async Task RecognizeAsync_NeitherTheDocumentNorItsBase64NorTheKey_IsEverLogged()
    {
        var logs = new RecordingLoggerProvider();
        var (sut, handler, _) = Create(o => o.ApiKey = ApiKey, logs);
        var base64 = Convert.ToBase64String(ScannedPdf);
        var answers = new Queue<HttpResponseMessage>();
        answers.Enqueue(Json(HttpStatusCode.OK, RecordedText("ocr-3-pages.json")));
        answers.Enqueue(Json(HttpStatusCode.UnprocessableEntity, RecordedText("error-422.json").Replace("JVBERi0xLjQKJeLjz9MKMSAwIG9iago8PCAvVHlwZSAvQ2F0YWxvZyAvUGFnZXMgMiAwIFIgPj4KZW5kb2JqCg==", base64)));
        answers.Enqueue(Json(HttpStatusCode.TooManyRequests, "{}"));
        handler.When(HttpMethod.Post, OcrUrl).Respond(_ => answers.Dequeue());

        var read = await sut.RecognizeAsync(Pdf(), CancellationToken.None);
        var refused = await sut.RecognizeAsync(Pdf(), CancellationToken.None);
        var limited = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        read.IsSuccess.Should().BeTrue();
        refused.Error.Message.Should().Contain("body.document.document_url: Value error, the document could not be read")
            .And.NotContain(base64[..32], "a 422 echoes the input it refused");
        limited.IsFailure.Should().BeTrue();
        logs.Entries.Should().NotBeEmpty("the calls are logged, without their content");
        foreach (var (_, _, message) in logs.Entries)
        {
            message.Should().NotContain(base64[..32]).And.NotContain("base64,").And.NotContain(ApiKey);
            message.Should().NotContain("Rapport d'inspection", "the text read is the document's content too");
            message.Should().NotContain(Encoding.Latin1.GetString(ScannedPdf, 0, 16), "nor are the raw bytes");
        }
    }

    [Theory]
    [InlineData(0, "application/pdf", null, "The document is empty.")]
    [InlineData(1, "text/plain", null, "not 'text/plain'")]
    [InlineData(1, "", null, "not ''")]
    [InlineData(1, "application/pdf", new int[0], "No page asked")]
    [InlineData(1, "application/pdf", new[] { 0, -1 }, "negative")]
    [InlineData(1, "application/pdf", new[] { 1, 1 }, "asked twice")]
    public async Task RecognizeAsync_AnInvalidRequest_IsInvalidRequest_WithNoCall(int bytes, string mediaType, int[]? pages, string reason)
    {
        var (sut, handler, _) = Create();
        var bodies = Capture(handler, Answer(RecordedText("ocr-image.json")));

        var result = await sut.RecognizeAsync(
            new DocumentRecognitionRequest { Content = new byte[bytes], MediaType = mediaType, Pages = pages },
            CancellationToken.None);

        result.Error.Code.Should().Be("AI.InvalidRequest");
        result.Error.Message.Should().Contain(reason);
        bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task RecognizeAsync_ADocumentLargerThanTheOptionsTake_IsInvalidRequest_WithNoCall()
    {
        var (sut, handler, _) = Create(o => o.MaxDocumentBytes = 1000);
        var bodies = Capture(handler, Answer(RecordedText("ocr-image.json")));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.InvalidRequest");
        result.Error.Message.Should().Contain($"{ScannedPdf.Length} bytes, more than the 1000");
        bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task RecognizeAsync_MisconfiguredOptions_FailWithoutTheKey_AndWithNoCall()
    {
        var (sut, handler, _) = Create(o =>
        {
            o.ApiKey = ApiKey;
            o.Model = " ";
        });
        var bodies = Capture(handler, Answer(RecordedText("ocr-image.json")));

        var result = await sut.RecognizeAsync(Pdf(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.DocumentRecognitionFailed");
        result.Error.Message.Should().Contain("misconfigured: Model is required").And.NotContain(ApiKey);
        bodies.Should().BeEmpty();
    }

    [Theory]
    [InlineData("api.mistral.ai", "k", "m", 1L, 1, "BaseUrl")]
    [InlineData("ftp://api.mistral.ai", "k", "m", 1L, 1, "BaseUrl")]
    [InlineData(BaseUrl, "", "m", 1L, 1, "ApiKey")]
    [InlineData(BaseUrl, "k", "", 1L, 1, "Model")]
    [InlineData(BaseUrl, "k", "m", 0L, 1, "MaxDocumentBytes")]
    [InlineData(BaseUrl, "k", "m", 52428801L, 1, "MaxDocumentBytes")]
    [InlineData(BaseUrl, "k", "m", 1L, 0, "TimeoutSeconds")]
    public void Options_ThatCannotServeARequest_AreInvalid(string baseUrl, string apiKey, string model, long maxBytes, int timeout, string named)
    {
        var options = new MistralOcrOptions
        {
            BaseUrl = baseUrl,
            ApiKey = apiKey,
            Model = model,
            MaxDocumentBytes = maxBytes,
            TimeoutSeconds = timeout,
        };

        options.IsValid().Should().BeFalse();
        options.Problem().Should().StartWith(named);
    }

    [Fact]
    public void Options_ByDefault_NeedOnlyAKey()
    {
        var options = new MistralOcrOptions();
        options.Problem().Should().Be("ApiKey is required");

        options.ApiKey = "k";

        options.IsValid().Should().BeTrue();
        options.BaseUrl.Should().Be("https://api.mistral.ai");
        options.Model.Should().Be("mistral-ocr-latest");
        options.MaxDocumentBytes.Should().Be(50L * 1024 * 1024);
        options.TimeoutSeconds.Should().Be(300);
    }

    private static DocumentRecognitionRequest Pdf() => new() { Content = ScannedPdf, MediaType = "application/pdf" };

    private static (MistralDocumentTextRecognizer Sut, MockHttpMessageHandler Handler, MistralOcrOptions Options) Create(
        Action<MistralOcrOptions>? configure = null,
        ILoggerProvider? logs = null)
    {
        var options = new MistralOcrOptions { BaseUrl = BaseUrl, ApiKey = ApiKey };
        configure?.Invoke(options);
        // Not disposed: the loggers outlive this method.
        var factory = LoggerFactory.Create(b =>
        {
            b.SetMinimumLevel(LogLevel.Trace);
            if (logs is not null)
            {
                b.AddProvider(logs);
            }
        });
        var handler = new MockHttpMessageHandler();
        var client = new MistralOcrHttpClient(
            handler.ToHttpClient(),
            Options.Create(options),
            factory.CreateLogger<MistralOcrHttpClient>());
        var sut = new MistralDocumentTextRecognizer(
            client,
            Options.Create(options),
            factory.CreateLogger<MistralDocumentTextRecognizer>());
        return (sut, handler, options);
    }

    private static List<string> Capture(MockHttpMessageHandler handler, Func<HttpResponseMessage> answer)
    {
        var bodies = new List<string>();
        handler.When(HttpMethod.Post, OcrUrl).Respond(request =>
        {
            bodies.Add(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return answer();
        });
        return bodies;
    }

    private static Func<HttpResponseMessage> Answer(string json) => () => Json(HttpStatusCode.OK, json);

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string RecordedText(string name) => File.ReadAllText(RecordedPath(name));

    private static byte[] Recorded(string name) => File.ReadAllBytes(RecordedPath(name));

    private static string RecordedPath(string name) => Path.Combine(AppContext.BaseDirectory, "Ocr", "Recorded", name);
}
