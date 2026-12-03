// -----------------------------------------------------------------------
// <copyright file="RequestClassifierRegistrationTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.DependencyInjection;
using Compendium.Adapters.Classification.Services;
using Compendium.Adapters.Classification.Tests.Services;
using Compendium.Adapters.Classification.Tests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Compendium.Adapters.Classification.Tests.DependencyInjection;

public sealed class RequestClassifierRegistrationTests : IDisposable
{
    private readonly string _centroidsPath = Path.Combine(Path.GetTempPath(), $"centroids-{Guid.NewGuid():N}.json");
    private readonly HashingEmbedder _embedder = new() { Vectors = _ => [1, 0, 0], };
    private readonly ScriptedChatProvider _chat = new ScriptedChatProvider().Answers("""{"complexity":"complex","confidence":0.9,"needs":["math"]}""");

    public RequestClassifierRegistrationTests() =>
        File.WriteAllText(_centroidsPath, EmbeddingRequestClassifierTests.AxisModel().ToJson());

    public void Dispose() => File.Delete(_centroidsPath);

    [Fact]
    public async Task AddCompendiumRequestClassifier_WithoutFallback_RegistersTheEmbeddingClassifierOnTheOnlyProvider()
    {
        var services = new ServiceCollection().AddSingleton<IAIProvider>(_embedder);

        services.AddCompendiumRequestClassifier(o => o.CentroidsPath = _centroidsPath);
        using var sp = services.BuildServiceProvider();

        var classifier = sp.GetRequiredService<IRequestClassifier>();
        classifier.Should().BeOfType<EmbeddingRequestClassifier>().And.BeSameAs(sp.GetRequiredService<IRequestClassifier>());
        var classification = await classifier.ClassifyAsync(new ClassificationRequest { Message = "hello" });
        classification.Value.Complexity.Should().Be(RequestComplexity.Simple);
        _embedder.Requests.Should().ContainSingle().Which.Model.Should().Be("axis-3");
    }

    [Fact]
    public async Task AddCompendiumRequestClassifier_WithConfiguration_BindsTheSectionAndPicksTheProvidersById()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RequestClassifier:CentroidsPath"] = _centroidsPath,
                ["RequestClassifier:EmbeddingProvider"] = "test-embedder",
                ["RequestClassifier:Embedding:MaxInputCharacters"] = "100",
                ["RequestClassifier:MarginThreshold"] = "2",
                ["RequestClassifier:FallbackProvider"] = "mistral",
                ["RequestClassifier:Fallback:Model"] = "small-model",
                ["RequestClassifier:Fallback:MaxTokens"] = "32",
            })
            .Build();
        var services = new ServiceCollection()
            .AddSingleton<IAIProvider>(_chat)
            .AddSingleton<IAIProvider>(_embedder);

        services.AddCompendiumRequestClassifier(configuration);
        using var sp = services.BuildServiceProvider();

        var options = sp.GetRequiredService<IOptions<RequestClassifierOptions>>().Value;
        options.Embedding.MaxInputCharacters.Should().Be(100);
        options.Fallback!.MaxTokens.Should().Be(32);
        var classifier = sp.GetRequiredService<IRequestClassifier>();
        classifier.Should().BeOfType<CascadingRequestClassifier>();

        // A threshold of 2 sends every request to the fallback, which knows the needs of the centroids.
        var classification = await classifier.ClassifyAsync(new ClassificationRequest { Message = "integrate x" });

        classification.Value.Complexity.Should().Be(RequestComplexity.Complex);
        classification.Value.Needs.Should().Equal("math");
        classification.Value.Stage.Should().Be(ClassificationStage.Model);
        _embedder.Requests.Should().ContainSingle();
        _chat.Requests.Should().ContainSingle().Which.Model.Should().Be("small-model");
    }

    [Fact]
    public void AddCompendiumRequestClassifier_UnknownProvider_FailsTheResolution()
    {
        var services = new ServiceCollection().AddSingleton<IAIProvider>(_embedder);

        services.AddCompendiumRequestClassifier(o =>
        {
            o.CentroidsPath = _centroidsPath;
            o.EmbeddingProvider = "absent";
        });
        using var sp = services.BuildServiceProvider();

        FluentActions.Invoking(() => sp.GetRequiredService<IRequestClassifier>())
            .Should().Throw<InvalidOperationException>().WithMessage("*'absent'*");
    }

    [Fact]
    public void AddCompendiumRequestClassifier_InvalidCentroids_FailsTheResolution()
    {
        File.WriteAllText(_centroidsPath, "{}");
        var services = new ServiceCollection().AddSingleton<IAIProvider>(_embedder);

        services.AddCompendiumRequestClassifier(o => o.CentroidsPath = _centroidsPath);
        using var sp = services.BuildServiceProvider();

        FluentActions.Invoking(() => sp.GetRequiredService<IRequestClassifier>())
            .Should().Throw<InvalidOperationException>().WithMessage($"{_centroidsPath}*");
    }

    public static TheoryData<string, Action<RequestClassifierOptions>> InvalidOptions() => new()
    {
        { "no centroids", _ => { } },
        { "threshold above 2", o => o.MarginThreshold = 2.5 },
        { "negative threshold", o => o.MarginThreshold = -0.1 },
        { "no embedding options", o => o.Embedding = null! },
        { "fallback without model", o => o.Fallback = new ModelRequestClassifierOptions { Model = " " } },
    };

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public void AddCompendiumRequestClassifier_InvalidOptions_FailTheValidation(string reason, Action<RequestClassifierOptions> misconfigure)
    {
        var services = new ServiceCollection().AddSingleton<IAIProvider>(_embedder);

        services.AddCompendiumRequestClassifier(o =>
        {
            o.CentroidsPath = reason == "no centroids" ? string.Empty : _centroidsPath;
            misconfigure(o);
        });
        using var sp = services.BuildServiceProvider();

        FluentActions.Invoking(() => sp.GetRequiredService<IRequestClassifier>())
            .Should().Throw<OptionsValidationException>(reason);
    }

    [Fact]
    public void AddCompendiumRequestClassifier_NullArguments_Throw()
    {
        var services = new ServiceCollection();

        FluentActions.Invoking(() => services.AddCompendiumRequestClassifier((IConfiguration)null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => services.AddCompendiumRequestClassifier((Action<RequestClassifierOptions>)null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => ((IServiceCollection)null!).AddCompendiumRequestClassifier(_ => { })).Should().Throw<ArgumentNullException>();
    }
}
