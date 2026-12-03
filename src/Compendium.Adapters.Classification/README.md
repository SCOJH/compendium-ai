# Compendium.Adapters.Classification

An `IRequestClassifier` (from `Compendium.Abstractions.AI`): it tells how demanding a request is (`Simple`,
`Standard`, `Complex`) and what it needs (a vocabulary of your own, such as `code` or `math`), with a confidence, so a
caller can route it to a model of the right size. No HTTP of its own: it goes through the `IAIProvider`s you already
registered.

- **Embeddings stage** (`EmbeddingRequestClassifier`): the message, cut to `MaxInputCharacters`, is embedded once and
  compared (cosine) to centroids learnt from a labelled corpus. The class is the nearest centroid; `Margin` is the
  similarity of the best class minus the second; `Confidence` a softmax of the similarities; a need is detected when
  the message is nearer the centroid of the examples that have it than of those that do not. The context is not used.
- **Model stage** (`ModelRequestClassifier`): a small chat model answers in structured output, on a closed enum,
  temperature 0 and a few tokens (JSON Schema when the provider constrains it, the schema in the prompt otherwise); the
  last turns of the context are given to it. An answer outside the schema is `AI.ClassificationFailed`.
- **Cascade** (`CascadingRequestClassifier`): the embeddings stage answers when its margin is at or above
  `MarginThreshold`; below it, the model stage is asked and its answer (or error) returned.

Every failure is a `Result.Failure`: the provider's own error as it came, `AI.ClassificationFailed` for an answer that
cannot be read, `AI.InvalidRequest` for an empty message. What to do on failure, below a confidence or past a delay is
the caller's choice: none of it is decided here.

## Quick start

Train the centroids once, offline, with the embedding model you will classify with, and ship the file:

```csharp
var model = await CentroidTrainer.TrainAsync(embedder, "my-embedding-model", labelledRequests, cancellationToken: ct);
File.WriteAllText("centroids.json", model.Value.ToJson());
```

Then register the classifier:

```csharp
services.AddCompendiumRequestClassifier(builder.Configuration);   // section "RequestClassifier"
// or
services.AddCompendiumRequestClassifier(o => o.CentroidsPath = "centroids.json");

var classification = await classifier.ClassifyAsync(new ClassificationRequest { Message = text, Context = lastTurns }, ct);
```

```jsonc
{
  "RequestClassifier": {
    "CentroidsPath": "centroids.json",
    "EmbeddingProvider": "mistral",          // an IAIProvider.ProviderId; unset, the only IAIProvider registered
    "MarginThreshold": 0.10,
    "FallbackProvider": "mistral",           // the chat provider of the model stage
    "Fallback": {
      "Model": "ministral-8b-latest"         // an example: any small model with structured output
    }
  }
}
```

| Option | Default | |
|---|---|---|
| `CentroidsPath` | — | Required. The JSON of a `CentroidModel` (`CentroidModel.ToJson()`); its `embeddingModel` is the model asked for the embeddings. |
| `EmbeddingProvider` | unset | The `ProviderId` of the embeddings provider; unset, the `IAIProvider` registered. |
| `Embedding:MaxInputCharacters` | `2048` | The message is cut there (whitespace trimmed, never inside a surrogate pair). |
| `Embedding:Temperature` | `0.05` | The softmax temperature of `Confidence`. |
| `MarginThreshold` | `0.10` | 0 to 2. Below it, the model stage is asked. Calibrate it on your own embedding model: cosine scales differ from one model to the next. |
| `FallbackProvider` | unset | The `ProviderId` of the chat provider; unset, the `IAIProvider` registered. |
| `Fallback` | unset | Unset, no model stage: the embeddings stage alone. |
| `Fallback:Model` | — | Required with `Fallback`. No model is assumed. |
| `Fallback:Temperature` | `0` | |
| `Fallback:MaxTokens` | `64` | At least 16. |
| `Fallback:MaxContextMessages` | `4` | The last turns of `ClassificationRequest.Context` given to the model. |
| `Fallback:MaxInputCharacters` | `2048` | Each turn and the message are cut there. |

- Options that cannot serve fail the start (`ValidateOnStart`); a centroids file that cannot be read, or a provider id
  that is not registered, fails the first resolution of `IRequestClassifier`.
- The needs the model stage may answer are those of the centroids file, so both stages speak the same vocabulary.

## Precision and latency

The unit tests train on a fixed, versioned corpus (`tests/.../Corpus/requests.jsonl`, 133 requests in English and
French, two thirds to train, one third held out) with a deterministic, lexical test embedder, and assert the precision
written in `CorpusAccuracyTests`. A lexical embedder is a floor: measure the precision with your own embedding model and
corpus before relying on it. `ClassifierLatencyBenchTests` measures the embeddings stage's own work (embeddings
replayed, no network) and asserts its p95 stays under 50 ms; the embedding call comes on top.

## License

MIT — same as Compendium itself.
