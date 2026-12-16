// -----------------------------------------------------------------------
// <copyright file="ContentPart.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// A part of a message's content beyond its text: see <see cref="Message.Parts"/>. Each adapter translates it into its
/// provider's own shape, or refuses the request with <see cref="AIErrors.UnsupportedContent"/>: a part is never dropped.
/// </summary>
/// <remarks>Serialised with a <c>type</c> discriminator: <c>text</c>, <c>image</c>, <c>document</c>.</remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextPart), "text")]
[JsonDerivedType(typeof(ImagePart), "image")]
[JsonDerivedType(typeof(DocumentPart), "document")]
public abstract record ContentPart;

/// <summary>
/// A text part, to put text between two other parts.
/// </summary>
/// <param name="Text">The text.</param>
public sealed record TextPart(string Text) : ContentPart;

/// <summary>
/// An image the model looks at: its bytes, or a URL the provider fetches itself.
/// </summary>
/// <param name="MediaType">The image's media type: <c>image/png</c>, <c>image/jpeg</c>, <c>image/gif</c> or <c>image/webp</c>.</param>
/// <param name="Bytes">The image's bytes; when given, <paramref name="Url"/> is not read.</param>
/// <param name="Url">The image's address, for a provider that fetches it; read only without <paramref name="Bytes"/>.</param>
public sealed record ImagePart(string MediaType, ReadOnlyMemory<byte>? Bytes = null, Uri? Url = null) : ContentPart
{
    /// <summary>
    /// Creates an image part from its bytes.
    /// </summary>
    public static ImagePart FromBytes(string mediaType, ReadOnlyMemory<byte> bytes) => new(mediaType, bytes);

    /// <summary>
    /// Creates an image part from an address the provider fetches.
    /// </summary>
    public static ImagePart FromUrl(string mediaType, Uri url) => new(mediaType, Url: url);
}

/// <summary>
/// A document the model reads itself, pages and images included, rather than a text extracted from it.
/// </summary>
/// <param name="MediaType">The document's media type: <c>application/pdf</c>.</param>
/// <param name="Bytes">The document's bytes.</param>
public sealed record DocumentPart(string MediaType, ReadOnlyMemory<byte> Bytes) : ContentPart
{
    /// <summary>
    /// The media type of a PDF.
    /// </summary>
    public const string Pdf = "application/pdf";
}

/// <summary>
/// What a model reads (<see cref="AIModel.InputModalities"/>).
/// </summary>
[Flags]
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Modalities
{
    /// <summary>
    /// Nothing.
    /// </summary>
    None = 0,

    /// <summary>
    /// Text.
    /// </summary>
    Text = 1,

    /// <summary>
    /// Images (<see cref="ImagePart"/>).
    /// </summary>
    Image = 2,

    /// <summary>
    /// PDF documents read as such (<see cref="DocumentPart"/>).
    /// </summary>
    Pdf = 4,

    /// <summary>
    /// Audio.
    /// </summary>
    Audio = 8
}

/// <summary>
/// Helpers for the content parts of a request.
/// </summary>
public static class ContentParts
{
    /// <summary>
    /// What an adapter that sends text only calls before any request: <see cref="AIErrors.UnsupportedContent"/> when a
    /// message of <paramref name="request"/> carries a <see cref="Message.Parts"/> part, success otherwise.
    /// </summary>
    /// <param name="request">The request about to be sent.</param>
    /// <param name="provider">The provider's id, for the message of the error.</param>
    public static Result TextOnly(CompletionRequest request, string provider)
    {
        ArgumentNullException.ThrowIfNull(request);
        foreach (var message in request.Messages ?? [])
        {
            if (message.Parts is { Count: > 0 } parts)
            {
                return Result.Failure(AIErrors.UnsupportedContent(
                    $"The {provider} adapter sends text only: a message carries a {Describe(parts[0])} part."));
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// A part as a message names it: its kind and its media type.
    /// </summary>
    public static string Describe(ContentPart part) => part switch
    {
        ImagePart image => $"image ({image.MediaType})",
        DocumentPart document => $"document ({document.MediaType})",
        _ => "text",
    };
}
