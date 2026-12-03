// -----------------------------------------------------------------------
// <copyright file="ServiceCollectionExtensions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Classification.Centroids;
using Compendium.Adapters.Classification.Configuration;
using Compendium.Adapters.Classification.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters.Classification.DependencyInjection;

/// <summary>
/// DI registration helpers for the request classifiers.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the <see cref="IRequestClassifier"/> by embeddings, with its chat-model fallback when
    /// <see cref="RequestClassifierOptions.Fallback"/> is set, bound to a configuration section (the
    /// <c>RequestClassifier</c> section is bound). The providers are the <see cref="IAIProvider"/>s already registered.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">A configuration root.</param>
    public static IServiceCollection AddCompendiumRequestClassifier(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<RequestClassifierOptions>().Bind(configuration.GetSection(RequestClassifierOptions.SectionName));
        return services.AddCompendiumRequestClassifierCore();
    }

    /// <summary>
    /// Registers the <see cref="IRequestClassifier"/> by embeddings, with its chat-model fallback when
    /// <see cref="RequestClassifierOptions.Fallback"/> is set, using an inline configuration callback.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Callback to mutate <see cref="RequestClassifierOptions"/>.</param>
    public static IServiceCollection AddCompendiumRequestClassifier(
        this IServiceCollection services,
        Action<RequestClassifierOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddOptions<RequestClassifierOptions>().Configure(configure);
        return services.AddCompendiumRequestClassifierCore();
    }

    private static IServiceCollection AddCompendiumRequestClassifierCore(this IServiceCollection services)
    {
        // A misconfiguration fails the start (or the first resolution), not a classification.
        services.AddOptions<RequestClassifierOptions>()
            .Validate(options => options.IsValid(), RequestClassifierOptions.InvalidMessage)
            .ValidateOnStart();

        services.AddSingleton<IRequestClassifier>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<RequestClassifierOptions>>().Value;

            var centroids = CentroidModel.Parse(File.ReadAllText(options.CentroidsPath));
            if (centroids.IsFailure)
            {
                throw new InvalidOperationException($"{options.CentroidsPath}: {centroids.Error.Message}");
            }

            var embeddings = new EmbeddingRequestClassifier(
                Provider(sp, options.EmbeddingProvider),
                centroids.Value,
                options.Embedding);
            if (options.Fallback is null)
            {
                return embeddings;
            }

            var fallback = new ModelRequestClassifier(
                Provider(sp, options.FallbackProvider),
                options.Fallback,
                centroids.Value.Needs.Select(n => n.Need).ToList(),
                sp.GetService<ILogger<ModelRequestClassifier>>());
            return new CascadingRequestClassifier(
                embeddings,
                fallback,
                options.MarginThreshold,
                sp.GetService<ILogger<CascadingRequestClassifier>>());
        });

        return services;
    }

    private static IAIProvider Provider(IServiceProvider sp, string? providerId) =>
        providerId is null
            ? sp.GetRequiredService<IAIProvider>()
            : sp.GetServices<IAIProvider>().FirstOrDefault(p => string.Equals(p.ProviderId, providerId, StringComparison.Ordinal))
              ?? throw new InvalidOperationException($"No IAIProvider '{providerId}' is registered for the request classifier.");
}
