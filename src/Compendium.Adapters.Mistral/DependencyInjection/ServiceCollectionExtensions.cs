// -----------------------------------------------------------------------
// <copyright file="ServiceCollectionExtensions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Mistral.Configuration;
using Compendium.Adapters.Mistral.Http;
using Compendium.Adapters.Mistral.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters.Mistral.DependencyInjection;

/// <summary>
/// DI extensions for the Mistral Compendium adapter.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers Mistral as the <see cref="IAIProvider"/> with options bound from
    /// <paramref name="configuration"/> at section <see cref="MistralOptions.SectionName"/>.
    /// </summary>
    public static IServiceCollection AddCompendiumMistral(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<MistralOptions>(configuration.GetSection(MistralOptions.SectionName));
        return services.AddCompendiumMistralCore();
    }

    /// <summary>
    /// Registers Mistral as the <see cref="IAIProvider"/> with options configured inline.
    /// </summary>
    public static IServiceCollection AddCompendiumMistral(
        this IServiceCollection services,
        Action<MistralOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.Configure(configureOptions);
        return services.AddCompendiumMistralCore();
    }

    /// <summary>
    /// Registers the <see cref="IDocumentTextRecognizer"/> over Mistral's <c>/v1/ocr</c>, bound to a configuration section
    /// (the <see cref="MistralOcrOptions.SectionName"/> section is bound).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">A configuration root.</param>
    public static IServiceCollection AddCompendiumMistralOcr(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<MistralOcrOptions>().Bind(configuration.GetSection(MistralOcrOptions.SectionName));
        return services.AddCompendiumMistralOcrCore();
    }

    /// <summary>
    /// Registers the <see cref="IDocumentTextRecognizer"/> over Mistral's <c>/v1/ocr</c>, using an inline configuration
    /// callback.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Callback to mutate <see cref="MistralOcrOptions"/>.</param>
    public static IServiceCollection AddCompendiumMistralOcr(
        this IServiceCollection services,
        Action<MistralOcrOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddOptions<MistralOcrOptions>().Configure(configure);
        return services.AddCompendiumMistralOcrCore();
    }

    private static IServiceCollection AddCompendiumMistralCore(this IServiceCollection services)
    {
        services.AddHttpClient<MistralHttpClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<MistralOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .AddStandardResilienceHandler();

        services.AddSingleton<MistralAIProvider>();
        services.AddSingleton<IAIProvider>(sp => sp.GetRequiredService<MistralAIProvider>());

        return services;
    }

    // No resilience handler: Mistral bills the OCR by the page, so a retried request may be billed twice, and the
    // standard pipeline's 30-second total would cut a long document short. The HTTP timeout is the request's own.
    private static IServiceCollection AddCompendiumMistralOcrCore(this IServiceCollection services)
    {
        // A misconfiguration fails the start (or the first resolution), not a recognition.
        services.AddOptions<MistralOcrOptions>()
            .Validate(options => options.IsValid(), MistralOcrOptions.InvalidMessage)
            .ValidateOnStart();

        services.AddHttpClient<MistralOcrHttpClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<MistralOcrOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
        });

        services.AddSingleton<MistralDocumentTextRecognizer>();
        services.AddSingleton<IDocumentTextRecognizer>(sp => sp.GetRequiredService<MistralDocumentTextRecognizer>());

        return services;
    }
}
