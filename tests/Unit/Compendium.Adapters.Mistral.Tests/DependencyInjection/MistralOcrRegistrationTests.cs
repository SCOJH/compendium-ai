// -----------------------------------------------------------------------
// <copyright file="MistralOcrRegistrationTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;
using Compendium.Adapters.Mistral.DependencyInjection;
using Compendium.Adapters.Mistral.Http;
using Compendium.Adapters.Mistral.Tests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters.Mistral.Tests.DependencyInjection;

public class MistralOcrRegistrationTests
{
    [Fact]
    public void AddCompendiumMistralOcr_WithConfigureAction_RegistersTheRecognizer()
    {
        var services = Services();

        services.AddCompendiumMistralOcr(o =>
        {
            o.ApiKey = "k";
            o.TimeoutSeconds = 30;
        });
        using var sp = services.BuildServiceProvider();

        sp.GetRequiredService<IDocumentTextRecognizer>().Should().BeOfType<MistralDocumentTextRecognizer>();
        sp.GetRequiredService<IDocumentTextRecognizer>().Should().BeSameAs(sp.GetRequiredService<MistralDocumentTextRecognizer>());
        sp.GetRequiredService<IOptions<MistralOcrOptions>>().Value.TimeoutSeconds.Should().Be(30);
        sp.GetRequiredService<MistralOcrHttpClient>().Should().NotBeNull();
        sp.GetService<IAIProvider>().Should().BeNull("the OCR is registered on its own");
    }

    [Fact]
    public void AddCompendiumMistralOcr_WithConfiguration_BindsTheMistralOcrSection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MistralOcr:BaseUrl"] = "https://mistral.internal",
                ["MistralOcr:ApiKey"] = "k",
                ["MistralOcr:Model"] = "mistral-ocr-2512",
                ["MistralOcr:MaxDocumentBytes"] = "1000000",
                ["MistralOcr:TimeoutSeconds"] = "60",
            })
            .Build();
        var services = Services();

        services.AddCompendiumMistralOcr(configuration);
        using var sp = services.BuildServiceProvider();

        var options = sp.GetRequiredService<IOptions<MistralOcrOptions>>().Value;
        options.BaseUrl.Should().Be("https://mistral.internal");
        options.ApiKey.Should().Be("k");
        options.Model.Should().Be("mistral-ocr-2512");
        options.MaxDocumentBytes.Should().Be(1_000_000);
        options.TimeoutSeconds.Should().Be(60);
        sp.GetService<IDocumentTextRecognizer>().Should().NotBeNull();
    }

    [Theory]
    [InlineData("api.mistral.ai", "k")]
    [InlineData(MistralOcrOptions.DefaultBaseUrl, "")]
    public void AddCompendiumMistralOcr_WithOptionsThatCannotServe_FailsAtResolution(string baseUrl, string apiKey)
    {
        var services = Services();

        services.AddCompendiumMistralOcr(o =>
        {
            o.BaseUrl = baseUrl;
            o.ApiKey = apiKey;
        });
        using var sp = services.BuildServiceProvider();

        ((Action)(() => sp.GetRequiredService<IDocumentTextRecognizer>())).Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain("MistralOcrOptions: BaseUrl must be an absolute http or https URL, ApiKey and Model are required");
    }

    [Fact]
    public void AddCompendiumMistralOcr_ValidatesOnStart()
    {
        var services = Services();

        services.AddCompendiumMistralOcr(o => o.ApiKey = string.Empty);
        using var sp = services.BuildServiceProvider();

        // What a host runs before it starts.
        ((Action)(() => sp.GetRequiredService<IStartupValidator>().Validate())).Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public async Task AddCompendiumMistralOcr_NeverLogsTheKeyNorTheDocument_EvenAtTrace()
    {
        const string key = "mistral-registered-key-do-not-log";
        var document = Encoding.ASCII.GetBytes("%PDF-1.4 a scanned page that must stay out of the logs");
        var base64 = Convert.ToBase64String(document)[..24];
        var logs = new RecordingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        services.AddCompendiumMistralOcr(o => o.ApiKey = key);
        services.AddHttpClient<MistralOcrHttpClient>().ConfigurePrimaryHttpMessageHandler(() => new AnswerHandler());
        await using var sp = services.BuildServiceProvider();

        var result = await sp.GetRequiredService<IDocumentTextRecognizer>().RecognizeAsync(
            new DocumentRecognitionRequest { Content = document, MediaType = "application/pdf" },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        logs.Entries.Should().Contain(e => e.Category.StartsWith("System.Net.Http.HttpClient", StringComparison.Ordinal), "the client's own logging ran");
        logs.Entries.Should().NotContain(e =>
            e.Message.Contains(key, StringComparison.Ordinal)
            || e.Message.Contains(base64, StringComparison.Ordinal)
            || e.Message.Contains("scanned page", StringComparison.Ordinal));
    }

    [Fact]
    public void AddCompendiumMistralOcr_NullArguments_Throw()
    {
        var services = Services();

        ((Action)(() => services.AddCompendiumMistralOcr((Action<MistralOcrOptions>)null!))).Should().Throw<ArgumentNullException>();
        ((Action)(() => services.AddCompendiumMistralOcr((IConfiguration)null!))).Should().Throw<ArgumentNullException>();
        ((Action)(() => ((IServiceCollection)null!).AddCompendiumMistralOcr(_ => { }))).Should().Throw<ArgumentNullException>();
        ((Action)(() => ((IServiceCollection)null!).AddCompendiumMistralOcr(new ConfigurationBuilder().Build()))).Should().Throw<ArgumentNullException>();
    }

    private static ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        return services;
    }

    private sealed class AnswerHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"pages":[{"index":0,"markdown":"Text"}],"model":"mistral-ocr-2512","usage_info":{"pages_processed":1}}""",
                    Encoding.UTF8,
                    "application/json"),
            });
    }
}
