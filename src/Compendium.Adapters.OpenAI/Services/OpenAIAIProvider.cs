// -----------------------------------------------------------------------
// <copyright file="OpenAIAIProvider.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Abstractions.AI.Agents.Models;
using Compendium.Adapters.OpenAI.Configuration;
using Compendium.Adapters.OpenAI.Http;
using Compendium.Adapters.OpenAI.Http.Models;
using Compendium.Adapters.OpenAI.StructuredOutputs;
using Compendium.Adapters.OpenAI.Tools;

namespace Compendium.Adapters.OpenAI.Services;

/// <summary>
/// OpenAI implementation of <see cref="IAIProvider"/>. Provides chat completions, streaming,
/// embeddings, tool calling, and structured outputs against the OpenAI REST API.
/// </summary>
internal sealed class OpenAIAIProvider : IAIProvider
{
    private static readonly HashSet<string> KnownEmbeddingModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "text-embedding-3-small",
        "text-embedding-3-large",
        "text-embedding-ada-002"
    };

    // The models without json_schema: GPT-3.5, GPT-4 and GPT-4 Turbo, the first GPT-4o snapshot, o1-mini, o1-preview,
    // ChatGPT's own snapshots, and the ones that do not chat.
    private static readonly string[] NoJsonSchemaPrefixes =
    {
        "gpt-3.5", "gpt-4-", "gpt-4o-2024-05-13", "o1-mini", "o1-preview", "chatgpt-", "text-", "davinci", "babbage",
        "whisper", "tts-", "dall-e", "omni-moderation"
    };

    private readonly OpenAIHttpClient _httpClient;
    private readonly OpenAIOptions _options;
    private readonly ILogger<OpenAIAIProvider> _logger;

    public OpenAIAIProvider(
        OpenAIHttpClient httpClient,
        IOptions<OpenAIOptions> options,
        ILogger<OpenAIAIProvider> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public string ProviderId => "openai";

    /// <inheritdoc />
    public async Task<Result<CompletionResponse>> CompleteAsync(
        CompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        // Parts are not translated here yet: a request that carries one is refused, never sent without it.
        var textOnly = ContentParts.TextOnly(request, ProviderId);
        if (textOnly.IsFailure)
        {
            return Result.Failure<CompletionResponse>(textOnly.Error);
        }

        var model = string.IsNullOrEmpty(request.Model) ? _options.DefaultModel : request.Model;
        _logger.LogDebug("Sending OpenAI chat completion to model {Model}", model);

        var responseSchema = ResponseSchemaFor(request, model);
        if (responseSchema.IsFailure)
        {
            return Result.Failure<CompletionResponse>(responseSchema.Error);
        }

        var apiRequest = MapToApiRequest(request, model, stream: false, responseSchema.Value);
        var result = await _httpClient.CreateChatCompletionAsync(apiRequest, cancellationToken);
        return result.Match(
            r => Result.Success(MapToCompletionResponse(r)),
            error => Result.Failure<CompletionResponse>(error));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<Result<CompletionChunk>> StreamCompleteAsync(
        CompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // As in CompleteAsync: a part is refused, never dropped.
        var textOnly = ContentParts.TextOnly(request, ProviderId);
        if (textOnly.IsFailure)
        {
            yield return Result.Failure<CompletionChunk>(textOnly.Error);
            yield break;
        }

        var model = string.IsNullOrEmpty(request.Model) ? _options.DefaultModel : request.Model;
        _logger.LogDebug("Sending OpenAI streaming chat completion to model {Model}", model);

        var responseSchema = ResponseSchemaFor(request, model);
        if (responseSchema.IsFailure)
        {
            yield return Result.Failure<CompletionChunk>(responseSchema.Error);
            yield break;
        }

        var apiRequest = MapToApiRequest(request, model, stream: true, responseSchema.Value);

        var index = 0;
        await foreach (var chunk in _httpClient.StreamChatCompletionAsync(apiRequest, cancellationToken))
        {
            if (chunk.IsFailure)
            {
                yield return Result.Failure<CompletionChunk>(chunk.Error);
                yield break;
            }

            var completionChunk = MapToCompletionChunk(chunk.Value, index++);
            yield return Result.Success(completionChunk);

            if (completionChunk.IsFinal)
            {
                yield break;
            }
        }
    }

    /// <inheritdoc />
    public async Task<Result<EmbeddingResponse>> EmbedAsync(
        EmbeddingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Inputs == null || request.Inputs.Count == 0)
        {
            return Result.Failure<EmbeddingResponse>(
                AIErrors.InvalidRequest("At least one input is required to compute embeddings."));
        }

        var model = string.IsNullOrEmpty(request.Model) ? _options.DefaultEmbeddingModel : request.Model;
        var batchSize = Math.Max(1, _options.MaxEmbeddingsBatchSize);
        _logger.LogDebug(
            "Sending OpenAI embeddings request for {Count} inputs (batch size {Batch}, model {Model})",
            request.Inputs.Count,
            batchSize,
            model);

        var aggregated = new List<Embedding>(request.Inputs.Count);
        var totalPromptTokens = 0;
        var totalTokens = 0;

        for (var offset = 0; offset < request.Inputs.Count; offset += batchSize)
        {
            var slice = request.Inputs.Skip(offset).Take(batchSize).ToList();
            var batchRequest = new OpenAIEmbeddingsRequest
            {
                Model = model,
                Input = slice,
                Dimensions = request.Dimensions,
                User = request.UserId
            };

            var result = await _httpClient.CreateEmbeddingsAsync(batchRequest, cancellationToken);
            if (result.IsFailure)
            {
                return Result.Failure<EmbeddingResponse>(result.Error);
            }

            var batchOffset = offset;
            foreach (var data in result.Value.Data)
            {
                aggregated.Add(new Embedding
                {
                    Index = batchOffset + data.Index,
                    Vector = data.Embedding
                });
            }

            if (result.Value.Usage != null)
            {
                totalPromptTokens += result.Value.Usage.PromptTokens;
                totalTokens += result.Value.Usage.TotalTokens;
            }
        }

        return Result.Success(new EmbeddingResponse
        {
            Model = model,
            Embeddings = aggregated,
            Usage = new EmbeddingUsage { PromptTokens = totalPromptTokens }
        });
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<AIModel>>> ListModelsAsync(
        CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Fetching available models from OpenAI");
        var result = await _httpClient.ListModelsAsync(cancellationToken);
        return result.Match(
            apiModels => Result.Success<IReadOnlyList<AIModel>>(apiModels.Select(MapToAIModel).ToList()),
            error => Result.Failure<IReadOnlyList<AIModel>>(error));
    }

    /// <inheritdoc />
    /// <remarks>
    /// Every chat model from GPT-4o (2024-08-06) and GPT-4o mini on, the o-series from o1, GPT-4.1 and GPT-5; not GPT-3.5,
    /// GPT-4 and GPT-4 Turbo, the first GPT-4o snapshot (2024-05-13), o1-mini, o1-preview, nor <c>chatgpt-*</c>. An empty
    /// id is the default model.
    /// </remarks>
    public bool SupportsJsonSchema(string model) =>
        TakesJsonSchema(string.IsNullOrEmpty(model) ? _options.DefaultModel : model);

    /// <inheritdoc />
    public async Task<Result> HealthCheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _httpClient.ListModelsAsync(cancellationToken);
            return result.IsSuccess ? Result.Success() : Result.Failure(result.Error);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Health check failed for OpenAI provider");
            return Result.Failure(AIErrors.ProviderUnavailable("openai"));
        }
    }

    private OpenAIChatCompletionRequest MapToApiRequest(CompletionRequest request, string model, bool stream, JsonElement? responseSchema)
    {
        var messages = new List<OpenAIChatMessage>();
        if (!string.IsNullOrEmpty(request.SystemPrompt))
        {
            messages.Add(new OpenAIChatMessage { Role = "system", Content = request.SystemPrompt });
        }
        foreach (var msg in request.Messages)
        {
            messages.Add(new OpenAIChatMessage
            {
                Role = msg.Role.ToString().ToLowerInvariant(),
                Content = msg.Content,
                Name = msg.Name
            });
        }

        var apiRequest = new OpenAIChatCompletionRequest
        {
            Model = model,
            Messages = messages,
            Temperature = request.Temperature ?? CompletionRequest.FallbackTemperature,
            MaxTokens = request.MaxTokens ?? _options.DefaultMaxTokens,
            TopP = request.TopP,
            FrequencyPenalty = request.FrequencyPenalty,
            PresencePenalty = request.PresencePenalty,
            Stop = request.StopSequences?.ToList(),
            Stream = stream,
            User = request.UserId
        };
        if (stream)
        {
            apiRequest.StreamOptions = new OpenAIStreamOptions { IncludeUsage = true };
        }

        ApplyReasoning(apiRequest, request.Reasoning);
        ApplyTools(apiRequest, request);
        ApplyResponseFormat(apiRequest, request, responseSchema);
        return apiRequest;
    }

    /// <summary>
    /// The reasoning models' channel (o-series, GPT-5): <c>reasoning_effort</c>, and the request they accept —
    /// <c>max_completion_tokens</c> instead of <c>max_tokens</c> (it bounds the reasoning too, so a budget is added to it
    /// as headroom), and no temperature, top_p or penalty, which they refuse. The Chat Completions API returns no reasoning
    /// text; the tokens it took come back as <see cref="UsageStats.ReasoningTokens"/>.
    /// </summary>
    private static void ApplyReasoning(OpenAIChatCompletionRequest apiRequest, ReasoningOptions? reasoning)
    {
        if (reasoning is null)
        {
            return;
        }

        apiRequest.ReasoningEffort = reasoning.Effort switch
        {
            ReasoningEffort.Low => "low",
            ReasoningEffort.Medium => "medium",
            ReasoningEffort.High or ReasoningEffort.XHigh or ReasoningEffort.Max => "high",
            _ => null,
        };
        apiRequest.MaxCompletionTokens = apiRequest.MaxTokens + Math.Max(0, reasoning.BudgetTokens ?? 0);
        apiRequest.MaxTokens = null;
        apiRequest.Temperature = null;
        apiRequest.TopP = null;
        apiRequest.FrequencyPenalty = null;
        apiRequest.PresencePenalty = null;
    }

    private static UsageStats MapUsage(OpenAIUsage? usage) => new()
    {
        PromptTokens = usage?.PromptTokens ?? 0,
        CompletionTokens = usage?.CompletionTokens ?? 0,
        ReasoningTokens = usage?.CompletionTokensDetails?.ReasoningTokens,
    };

    private static void ApplyTools(OpenAIChatCompletionRequest apiRequest, CompletionRequest request)
    {
        if (request.AdditionalParameters == null)
        {
            return;
        }

        if (request.AdditionalParameters.TryGetValue(OpenAIToolCallingExtensions.ToolsKey, out var toolsRaw)
            && toolsRaw is IReadOnlyList<AgentTool> tools
            && tools.Count > 0)
        {
            apiRequest.Tools = tools.Select(t => new OpenAIToolDefinition
            {
                Function = new OpenAIFunctionDefinition
                {
                    Name = t.Name,
                    Description = t.Description,
                    Parameters = ParseSchemaOrDefault(t.InputSchemaJson)
                }
            }).ToList();
        }

        if (request.AdditionalParameters.TryGetValue(OpenAIToolCallingExtensions.ToolChoiceKey, out var choiceRaw)
            && choiceRaw is string toolChoice
            && !string.IsNullOrEmpty(toolChoice))
        {
            apiRequest.ToolChoice = toolChoice switch
            {
                "auto" or "required" or "none" => toolChoice,
                _ => new { type = "function", function = new { name = toolChoice } }
            };
        }
    }

    private static bool TakesJsonSchema(string model) =>
        !string.IsNullOrWhiteSpace(model)
        && !KnownEmbeddingModels.Contains(model)
        && !string.Equals(model, "gpt-4", StringComparison.OrdinalIgnoreCase)
        && !NoJsonSchemaPrefixes.Any(prefix => model.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The <see cref="CompletionRequest.ResponseSchema"/> this adapter sends for <paramref name="model"/>, parsed once before
    /// any request: none when the request has none or the model does not take one, <c>AI.InvalidRequest</c> when it is
    /// invalid.
    /// </summary>
    private Result<JsonElement?> ResponseSchemaFor(CompletionRequest request, string model) =>
        request.ResponseSchema is { } schema && SupportsJsonSchema(model)
            ? schema.Parse().Map(parsed => (JsonElement?)parsed)
            : Result.Success<JsonElement?>(null);

    /// <summary>
    /// <see cref="CompletionRequest.ResponseSchema"/> first, as <c>json_schema</c>; on a model without it, a warning and
    /// the request as it was. Then the <see cref="OpenAIStructuredOutputExtensions"/> keys and the default JSON mode, as
    /// before.
    /// </summary>
    private void ApplyResponseFormat(OpenAIChatCompletionRequest apiRequest, CompletionRequest request, JsonElement? responseSchema)
    {
        if (request.ResponseSchema is { } wanted)
        {
            if (responseSchema is { } schema)
            {
                apiRequest.ResponseFormat = new OpenAIResponseFormat
                {
                    Type = "json_schema",
                    JsonSchema = new OpenAIJsonSchemaFormat
                    {
                        Name = wanted.Name,
                        Schema = schema,
                        Strict = wanted.Strict
                    }
                };
                return;
            }

            _logger.LogWarning(
                "OpenAI does not constrain model {Model} to a JSON schema: ResponseSchema {Schema} is not sent",
                apiRequest.Model,
                wanted.Name);
        }

        var parameters = request.AdditionalParameters;
        if (parameters != null
            && parameters.TryGetValue(OpenAIStructuredOutputExtensions.SchemaKey, out var schemaRaw)
            && schemaRaw is string schemaJson
            && !string.IsNullOrWhiteSpace(schemaJson))
        {
            var schemaName = parameters.TryGetValue(OpenAIStructuredOutputExtensions.SchemaNameKey, out var nameRaw)
                && nameRaw is string s
                ? s
                : "response";
            var strict = !parameters.TryGetValue(OpenAIStructuredOutputExtensions.StrictKey, out var strictRaw)
                || strictRaw is not bool b
                || b;

            apiRequest.ResponseFormat = new OpenAIResponseFormat
            {
                Type = "json_schema",
                JsonSchema = new OpenAIJsonSchemaFormat
                {
                    Name = schemaName,
                    Schema = JsonDocument.Parse(schemaJson).RootElement,
                    Strict = strict
                }
            };
            return;
        }

        var explicitJsonMode = parameters != null
            && parameters.TryGetValue(OpenAIStructuredOutputExtensions.JsonModeKey, out var jsonModeRaw)
            && jsonModeRaw is bool jsonModeFlag
            && jsonModeFlag;

        if (explicitJsonMode || _options.UseStructuredOutputsByDefault)
        {
            apiRequest.ResponseFormat = new OpenAIResponseFormat { Type = "json_object" };
        }
    }

    private static JsonElement? ParseSchemaOrDefault(string? schemaJson)
    {
        if (string.IsNullOrWhiteSpace(schemaJson))
        {
            return null;
        }
        try
        {
            return JsonDocument.Parse(schemaJson).RootElement;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static CompletionResponse MapToCompletionResponse(OpenAIChatCompletionResponse apiResponse)
    {
        var choice = apiResponse.Choices.FirstOrDefault();
        var message = choice?.Message;
        var content = message?.Content ?? string.Empty;

        IReadOnlyDictionary<string, object>? metadata = null;
        if (message?.ToolCalls != null && message.ToolCalls.Count > 0)
        {
            var invocations = message.ToolCalls.Select(MapToAgentToolInvocation).ToList();
            metadata = new Dictionary<string, object>
            {
                [OpenAIToolCallingExtensions.ToolCallsMetadataKey] = invocations
            };
        }

        return new CompletionResponse
        {
            Id = apiResponse.Id,
            Model = apiResponse.Model,
            Content = content,
            FinishReason = MapFinishReason(choice?.FinishReason),
            Usage = MapUsage(apiResponse.Usage),
            CreatedAt = apiResponse.Created > 0
                ? DateTimeOffset.FromUnixTimeSeconds(apiResponse.Created).UtcDateTime
                : DateTime.UtcNow,
            Metadata = metadata
        };
    }

    private static AgentToolInvocation MapToAgentToolInvocation(OpenAIToolCall toolCall)
    {
        return new AgentToolInvocation(
            ToolName: toolCall.Function?.Name ?? string.Empty,
            ArgumentsJson: toolCall.Function?.Arguments ?? "{}",
            ResultText: string.Empty,
            IsError: false,
            Latency: TimeSpan.Zero);
    }

    private static CompletionChunk MapToCompletionChunk(OpenAIStreamChunk chunk, int index)
    {
        var choice = chunk.Choices.FirstOrDefault();
        var isFinal = choice?.FinishReason != null;

        return new CompletionChunk
        {
            Id = chunk.Id,
            ContentDelta = choice?.Delta?.Content ?? string.Empty,
            Index = index,
            IsFinal = isFinal,
            FinishReason = isFinal ? MapFinishReason(choice?.FinishReason) : null,
            Usage = chunk.Usage != null ? MapUsage(chunk.Usage) : null
        };
    }

    private static FinishReason MapFinishReason(string? reason) => reason?.ToLowerInvariant() switch
    {
        "stop" => FinishReason.Stop,
        "length" => FinishReason.Length,
        "content_filter" => FinishReason.ContentFilter,
        "tool_calls" or "function_call" => FinishReason.ToolCall,
        null => FinishReason.InProgress,
        _ => FinishReason.Other
    };

    private static AIModel MapToAIModel(OpenAIModelInfo model)
    {
        var supportsEmbeddings = KnownEmbeddingModels.Contains(model.Id);
        var supportsChat = !supportsEmbeddings;
        return new AIModel
        {
            Id = model.Id,
            Name = model.Id,
            Provider = model.OwnedBy ?? "openai",
            SupportsStreaming = supportsChat,
            SupportsEmbeddings = supportsEmbeddings,
            SupportsVision = model.Id.Contains("gpt-4o", StringComparison.OrdinalIgnoreCase)
                || model.Id.Contains("vision", StringComparison.OrdinalIgnoreCase),
            SupportsTools = supportsChat
        };
    }
}
