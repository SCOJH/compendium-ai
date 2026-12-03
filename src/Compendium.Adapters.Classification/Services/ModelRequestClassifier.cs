// -----------------------------------------------------------------------
// <copyright file="ModelRequestClassifier.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;
using Compendium.Adapters.Classification.Centroids;
using Compendium.Adapters.Classification.Configuration;

namespace Compendium.Adapters.Classification.Services;

/// <summary>
/// An <see cref="IRequestClassifier"/> that asks a chat model for a structured answer:
/// <c>{"complexity": "simple" | "standard" | "complex", "confidence": 0..1, "needs": [...]}</c>, the needs taken from a
/// closed vocabulary. Meant as the fallback of the embedding classifier (<see cref="CascadingRequestClassifier"/>), on a
/// small, fast model.
/// </summary>
/// <remarks>
/// <para>
/// The request carries the answer's JSON Schema (<see cref="CompletionRequest.ResponseSchema"/>); when the provider does
/// not constrain the model (<see cref="IAIProvider.SupportsJsonSchema"/>), the schema is also written in the prompt. The
/// answer is checked either way: an answer that is not that JSON (cut, refused, a class or a need outside the
/// vocabulary, a confidence outside 0 to 1) is <see cref="AIErrors.ClassificationFailed"/>. The provider's error comes
/// back as it is.
/// </para>
/// <para>
/// The last <see cref="ModelRequestClassifierOptions.MaxContextMessages"/> turns of the context go with the message.
/// </para>
/// </remarks>
public sealed class ModelRequestClassifier : IRequestClassifier
{
    private const string SchemaName = "request_classification";

    private static readonly IReadOnlyDictionary<string, RequestComplexity> Classes = new Dictionary<string, RequestComplexity>(StringComparer.Ordinal)
    {
        ["simple"] = RequestComplexity.Simple,
        ["standard"] = RequestComplexity.Standard,
        ["complex"] = RequestComplexity.Complex,
    };

    private readonly IAIProvider _chat;
    private readonly ModelRequestClassifierOptions _options;
    private readonly IReadOnlyList<string> _needs;
    private readonly ILogger<ModelRequestClassifier>? _logger;
    private readonly ResponseSchema _schema;
    private readonly string _systemPrompt;

    /// <summary>
    /// Initializes a new instance of the <see cref="ModelRequestClassifier"/> class.
    /// </summary>
    /// <param name="chat">The provider of <see cref="ModelRequestClassifierOptions.Model"/>.</param>
    /// <param name="options">The model and its settings.</param>
    /// <param name="needs">
    /// The needs the model may detect, in the order they are reported: the same vocabulary as the centroids'
    /// (<see cref="CentroidModel.Needs"/>). Empty for none.
    /// </param>
    /// <param name="logger">The logger, or <see langword="null"/>.</param>
    public ModelRequestClassifier(
        IAIProvider chat,
        ModelRequestClassifierOptions options,
        IReadOnlyList<string> needs,
        ILogger<ModelRequestClassifier>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(needs);
        if (!options.IsValid())
        {
            throw new ArgumentException(
                "Model is required, Temperature must be from 0 to 2, MaxTokens at least 16, MaxContextMessages at least 0 " +
                "and MaxInputCharacters at least 1.",
                nameof(options));
        }

        if (needs.Any(string.IsNullOrWhiteSpace) || needs.Distinct(StringComparer.Ordinal).Count() != needs.Count)
        {
            throw new ArgumentException("The needs must be distinct and not blank.", nameof(needs));
        }

        _chat = chat;
        _options = options;
        _needs = needs.ToArray();
        _logger = logger;
        _schema = new ResponseSchema { Name = SchemaName, SchemaJson = BuildSchema(_needs) };
        _systemPrompt = BuildSystemPrompt(_needs);
    }

    /// <inheritdoc />
    public async Task<Result<RequestClassification>> ClassifyAsync(
        ClassificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return Result.Failure<RequestClassification>(AIErrors.InvalidRequest("The message to classify is empty."));
        }

        var systemPrompt = _chat.SupportsJsonSchema(_options.Model)
            ? _systemPrompt
            : $"{_systemPrompt}\n\nThe answer follows this JSON Schema:\n{_schema.SchemaJson}";

        var response = await _chat.CompleteAsync(
            new CompletionRequest
            {
                Model = _options.Model,
                SystemPrompt = systemPrompt,
                Messages = [Message.User(BuildUserMessage(request))],
                Temperature = _options.Temperature,
                MaxTokens = _options.MaxTokens,
                ResponseSchema = _schema,
                TenantId = request.TenantId,
                UserId = request.UserId,
            },
            cancellationToken).ConfigureAwait(false);
        if (response.IsFailure)
        {
            return Result.Failure<RequestClassification>(response.Error);
        }

        var parsed = Parse(response.Value.Content);
        if (parsed.IsFailure)
        {
            _logger?.LogWarning(
                "The classifier model {Model} gave an unusable answer (finish reason {FinishReason}).",
                _options.Model,
                response.Value.FinishReason);
            return parsed;
        }

        return Result.Success(parsed.Value with
        {
            Provider = _chat.ProviderId,
            Model = string.IsNullOrWhiteSpace(response.Value.Model) ? _options.Model : response.Value.Model,
        });
    }

    private string BuildUserMessage(ClassificationRequest request)
    {
        var text = new StringBuilder();
        var context = request.Context
            .Where(turn => !string.IsNullOrWhiteSpace(turn))
            .TakeLast(_options.MaxContextMessages)
            .ToList();
        if (context.Count > 0)
        {
            text.AppendLine("Previous turns, oldest first:");
            foreach (var turn in context)
            {
                text.Append("- ").AppendLine(MessageText.Truncate(turn, _options.MaxInputCharacters));
            }

            text.AppendLine();
        }

        text.AppendLine("Request to classify:");
        text.Append(MessageText.Truncate(request.Message, _options.MaxInputCharacters));
        return text.ToString();
    }

    private Result<RequestClassification> Parse(string content)
    {
        // A model the provider does not constrain may wrap its JSON in a code fence: the object alone is read.
        var start = content.IndexOf('{', StringComparison.Ordinal);
        var end = content.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            return Unusable("no JSON object");
        }

        try
        {
            using var document = JsonDocument.Parse(content.AsMemory(start, end - start + 1));
            var root = document.RootElement;

            if (!root.TryGetProperty("complexity", out var complexityElement) ||
                complexityElement.ValueKind != JsonValueKind.String ||
                !Classes.TryGetValue(complexityElement.GetString()!, out var complexity))
            {
                return Unusable("no known complexity");
            }

            if (!root.TryGetProperty("confidence", out var confidenceElement) ||
                confidenceElement.ValueKind != JsonValueKind.Number ||
                confidenceElement.GetDouble() is not (>= 0 and <= 1))
            {
                return Unusable("no confidence from 0 to 1");
            }

            var confidence = confidenceElement.GetDouble();

            var needs = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetProperty("needs", out var needsElement))
            {
                if (needsElement.ValueKind != JsonValueKind.Array)
                {
                    return Unusable("needs is not an array");
                }

                foreach (var need in needsElement.EnumerateArray())
                {
                    if (need.ValueKind != JsonValueKind.String || !_needs.Contains(need.GetString()!, StringComparer.Ordinal))
                    {
                        return Unusable("a need outside the vocabulary");
                    }

                    needs.Add(need.GetString()!);
                }
            }

            return Result.Success(new RequestClassification
            {
                Complexity = complexity,
                Confidence = confidence,
                Needs = _needs.Where(needs.Contains).ToList(),
                Stage = ClassificationStage.Model,
            });
        }
        catch (JsonException)
        {
            return Unusable("invalid JSON");
        }
    }

    private static Result<RequestClassification> Unusable(string reason) =>
        Result.Failure<RequestClassification>(AIErrors.ClassificationFailed($"the model's answer is unusable: {reason}"));

    private static string BuildSchema(IReadOnlyList<string> needs)
    {
        var properties = new Dictionary<string, object>
        {
            ["complexity"] = new { type = "string", @enum = Classes.Keys.ToArray() },
            ["confidence"] = new { type = "number" },
        };
        if (needs.Count > 0)
        {
            properties["needs"] = new { type = "array", items = new { type = "string", @enum = needs } };
        }

        return JsonSerializer.Serialize(new
        {
            type = "object",
            properties,
            required = properties.Keys.ToArray(),
            additionalProperties = false,
        });
    }

    private static string BuildSystemPrompt(IReadOnlyList<string> needs)
    {
        var prompt = new StringBuilder()
            .AppendLine("You classify a user's request before another model answers it. You never answer the request itself.")
            .AppendLine("Answer with one JSON object and nothing else.")
            .AppendLine("- complexity: \"simple\" for a short, direct request a small model answers as well as a large one;")
            .AppendLine("  \"standard\" for an ordinary request (some reasoning, a piece of writing, one tool call);")
            .AppendLine("  \"complex\" for multi-step reasoning, a long analysis, planning or design.")
            .Append("- confidence: from 0 to 1, how sure you are of the complexity.");
        if (needs.Count > 0)
        {
            prompt.AppendLine()
                .Append("- needs: those of ")
                .Append(string.Join(", ", needs.Select(n => $"\"{n}\"")))
                .Append(" the request needs; an empty array when it needs none.");
        }

        return prompt.ToString();
    }
}
