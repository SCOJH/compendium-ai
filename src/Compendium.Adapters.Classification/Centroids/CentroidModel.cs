// -----------------------------------------------------------------------
// <copyright file="CentroidModel.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Classification.Centroids;

/// <summary>
/// The centroids an <see cref="Services.EmbeddingRequestClassifier"/> classifies with, learned on a labeled corpus by
/// <see cref="CentroidTrainer"/> for one embedding model. It is plain JSON (<see cref="ToJson"/>, <see cref="Parse"/>),
/// versioned with the application that ships it: retrain it whenever the embedding model or the corpus changes.
/// </summary>
public sealed record CentroidModel
{
    /// <summary>The format this version of the package reads and writes (<see cref="FormatVersion"/>).</summary>
    public const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Gets the format of this model; <see cref="Parse"/> refuses any other than <see cref="CurrentFormatVersion"/>.</summary>
    public int FormatVersion { get; init; } = CurrentFormatVersion;

    /// <summary>
    /// Gets the embedding model the centroids were learned with, as in <see cref="EmbeddingRequest.Model"/>: the classifier
    /// embeds every message with it, since a centroid means nothing in another model's space.
    /// </summary>
    public required string EmbeddingModel { get; init; }

    /// <summary>Gets the length of every vector, the embedding model's dimensions.</summary>
    public required int Dimensions { get; init; }

    /// <summary>Gets one centroid per complexity class, each class exactly once.</summary>
    public required IReadOnlyList<ComplexityCentroid> Complexity { get; init; }

    /// <summary>Gets the needs the model detects, in the order the classifier reports them. Empty when it detects none.</summary>
    public IReadOnlyList<NeedCentroids> Needs { get; init; } = [];

    /// <summary>Gets the model as indented JSON, the form <see cref="Parse"/> reads.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions(JsonOptions) { WriteIndented = true });

    /// <summary>
    /// Reads a model written by <see cref="ToJson"/>, or <see cref="AIErrors.InvalidRequest"/> when the JSON is unreadable
    /// or the model does not hold together (see <see cref="Validate"/>).
    /// </summary>
    /// <param name="json">The model as JSON.</param>
    public static Result<CentroidModel> Parse(string json)
    {
        CentroidModel? model;
        try
        {
            model = JsonSerializer.Deserialize<CentroidModel>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Result.Failure<CentroidModel>(AIErrors.InvalidRequest($"The centroid model is not valid JSON: {ex.Message}"));
        }

        return model is null
            ? Result.Failure<CentroidModel>(AIErrors.InvalidRequest("The centroid model is empty."))
            : model.Validate();
    }

    /// <summary>
    /// Gets this model when it holds together, or <see cref="AIErrors.InvalidRequest"/>: the current format, an embedding
    /// model, every complexity class exactly once, distinct non-blank needs, and every vector of <see cref="Dimensions"/>
    /// finite values, not all zero.
    /// </summary>
    public Result<CentroidModel> Validate()
    {
        if (FormatVersion != CurrentFormatVersion)
        {
            return Invalid($"format {FormatVersion} is not {CurrentFormatVersion}");
        }

        if (string.IsNullOrWhiteSpace(EmbeddingModel))
        {
            return Invalid("it names no embedding model");
        }

        if (Dimensions < 1)
        {
            return Invalid($"dimensions {Dimensions} is below 1");
        }

        if (Complexity is null || Needs is null)
        {
            return Invalid("it has no centroids");
        }

        if (Complexity.Any(c => c is null) || Needs.Any(n => n is null))
        {
            return Invalid("it has a null centroid");
        }

        foreach (var complexity in Enum.GetValues<RequestComplexity>())
        {
            var count = Complexity.Count(c => c.Complexity == complexity);
            if (count != 1)
            {
                return Invalid($"class {complexity} has {count} centroids instead of one");
            }
        }

        if (Complexity.Count != Enum.GetValues<RequestComplexity>().Length)
        {
            return Invalid("it has an unknown complexity class");
        }

        if (Needs.Any(n => string.IsNullOrWhiteSpace(n.Need)) ||
            Needs.Select(n => n.Need).Distinct(StringComparer.Ordinal).Count() != Needs.Count)
        {
            return Invalid("its needs are blank or repeated");
        }

        var vectors = Complexity.Select(c => (Name: c.Complexity.ToString(), c.Vector))
            .Concat(Needs.SelectMany(n => new[] { (Name: n.Need, Vector: n.Present), (Name: n.Need, Vector: n.Absent) }));
        foreach (var (name, vector) in vectors)
        {
            if (!VectorMath.IsUsable(vector, Dimensions))
            {
                return Invalid($"a vector of '{name}' is not {Dimensions} finite values, not all zero");
            }
        }

        return Result.Success(this);
    }

    private static Result<CentroidModel> Invalid(string reason) =>
        Result.Failure<CentroidModel>(AIErrors.InvalidRequest($"The centroid model is invalid: {reason}."));
}

/// <summary>
/// The centroid of one complexity class: the normalized mean of its examples' normalized embeddings.
/// </summary>
public sealed record ComplexityCentroid
{
    /// <summary>Gets the class.</summary>
    public required RequestComplexity Complexity { get; init; }

    /// <summary>Gets the centroid, of unit length.</summary>
    public required float[] Vector { get; init; }

    /// <summary>Gets the number of examples it was learned on.</summary>
    public int Examples { get; init; }
}

/// <summary>
/// The two centroids of one need: the examples that have it and those that do not. The need is detected when the message
/// is closer to the first.
/// </summary>
public sealed record NeedCentroids
{
    /// <summary>Gets the need, as the classifier reports it (for instance <c>code</c>).</summary>
    public required string Need { get; init; }

    /// <summary>Gets the centroid of the examples that have the need, of unit length.</summary>
    public required float[] Present { get; init; }

    /// <summary>Gets the centroid of the examples that do not, of unit length.</summary>
    public required float[] Absent { get; init; }

    /// <summary>Gets the number of examples that have the need.</summary>
    public int Examples { get; init; }
}
