// -----------------------------------------------------------------------
// <copyright file="RequestCorpus.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Classification.Tests.TestSupport;

/// <summary>One message of the labeled corpus (<c>Corpus/requests.jsonl</c>).</summary>
internal sealed record CorpusEntry(string Id, string Lang, RequestComplexity Complexity, IReadOnlyList<string> Needs, string Split, string Text)
{
    public LabeledRequest ToLabeled() => new() { Message = Text, Complexity = Complexity, Needs = Needs };
}

/// <summary>
/// The fixed, labeled corpus: 133 short requests in French and English, three classes, four needs (<c>code</c>,
/// <c>math</c>, <c>web_search</c>, <c>writing</c>), every third message of each class held out as <c>test</c>.
/// </summary>
internal static class RequestCorpus
{
    private static readonly Lazy<IReadOnlyList<CorpusEntry>> Entries = new(Load);

    public static IReadOnlyList<CorpusEntry> All => Entries.Value;

    public static IReadOnlyList<CorpusEntry> Train => All.Where(e => e.Split == "train").ToList();

    public static IReadOnlyList<CorpusEntry> Test => All.Where(e => e.Split == "test").ToList();

    private static IReadOnlyList<CorpusEntry> Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Corpus", "requests.jsonl");
        return File.ReadLines(path)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line =>
            {
                var root = JsonDocument.Parse(line).RootElement;
                return new CorpusEntry(
                    root.GetProperty("id").GetString()!,
                    root.GetProperty("lang").GetString()!,
                    Enum.Parse<RequestComplexity>(root.GetProperty("complexity").GetString()!, ignoreCase: true),
                    root.GetProperty("needs").EnumerateArray().Select(n => n.GetString()!).ToList(),
                    root.GetProperty("split").GetString()!,
                    root.GetProperty("text").GetString()!);
            })
            .ToList();
    }
}
