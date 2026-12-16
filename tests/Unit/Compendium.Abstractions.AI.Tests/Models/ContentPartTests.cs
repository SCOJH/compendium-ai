// -----------------------------------------------------------------------
// <copyright file="ContentPartTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace Compendium.Abstractions.AI.Tests.Models;

/// <summary>
/// <see cref="Message.Parts"/>, the parts, <see cref="AIModel.InputModalities"/> and the refusal of an adapter that sends
/// text only.
/// </summary>
public sealed class ContentPartTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47 };

    [Fact]
    public void Message_WithoutParts_SerialisesAsBefore()
    {
        JsonSerializer.Serialize(Message.User("Hi")).Should().Be("""{"Role":"User","Content":"Hi","Name":null}""");
    }

    [Fact]
    public void Message_WithParts_RoundTripsThroughJsonWithATypeDiscriminator()
    {
        var message = Message.User(
            "Look:",
            ImagePart.FromBytes("image/png", Png),
            ImagePart.FromUrl("image/jpeg", new Uri("https://example.com/a.jpg")),
            new TextPart("and"),
            new DocumentPart(DocumentPart.Pdf, Png));

        var json = JsonSerializer.Serialize(message);
        var back = JsonSerializer.Deserialize<Message>(json)!;

        json.Should().Contain("\"Parts\":[{\"type\":\"image\",\"MediaType\":\"image/png\",\"Bytes\":\"iVBORw==\",\"Url\":null}");
        back.Parts.Should().HaveCount(4);
        back.Parts![0].Should().BeOfType<ImagePart>().Which.Bytes!.Value.ToArray().Should().Equal(Png);
        back.Parts[1].Should().BeOfType<ImagePart>().Which.Url.Should().Be(new Uri("https://example.com/a.jpg"));
        back.Parts[2].Should().Be(new TextPart("and"));
        back.Parts[3].Should().BeOfType<DocumentPart>().Which.MediaType.Should().Be("application/pdf");
    }

    [Fact]
    public void User_WithParts_KeepsTheTextAndThePartsInTheirOrder()
    {
        var image = ImagePart.FromBytes("image/png", Png);
        var text = new TextPart("then");

        var message = Message.User("First", image, text);

        message.Role.Should().Be(MessageRole.User);
        message.Content.Should().Be("First");
        message.Parts.Should().Equal(image, text);
    }

    [Fact]
    public void Reads_WithoutDeclaredModalities_IsTextOnly()
    {
        var model = new AIModel { Id = "m", Name = "m", Provider = "p" };

        model.InputModalities.Should().BeNull();
        model.Reads(Modalities.Text).Should().BeTrue();
        model.Reads(Modalities.Image).Should().BeFalse();
        model.Reads(Modalities.Pdf).Should().BeFalse();
    }

    [Fact]
    public void Reads_WithDeclaredModalities_NeedsEachOneAsked()
    {
        var model = new AIModel { Id = "m", Name = "m", Provider = "p", InputModalities = Modalities.Text | Modalities.Image };

        model.Reads(Modalities.Image).Should().BeTrue();
        model.Reads(Modalities.Image | Modalities.Pdf).Should().BeFalse();
    }

    [Fact]
    public void AIModel_WithoutModalities_LeavesThemOutOfJson()
    {
        JsonSerializer.Serialize(new AIModel { Id = "m", Name = "m", Provider = "p" }).Should().NotContain("InputModalities");
        JsonSerializer.Serialize(new AIModel { Id = "m", Name = "m", Provider = "p", InputModalities = Modalities.Text | Modalities.Pdf })
            .Should().Contain("\"InputModalities\":\"Text, Pdf\"");
    }

    [Fact]
    public void TextOnly_WithoutParts_Succeeds()
    {
        var request = new CompletionRequest
        {
            Model = "m",
            Messages = new[] { Message.User("Hi"), Message.User("Empty", Array.Empty<ContentPart>()) },
        };

        ContentParts.TextOnly(request, "openai").IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void TextOnly_WithAPart_IsUnsupportedContentNamingThePart()
    {
        var request = new CompletionRequest
        {
            Model = "m",
            Messages = new[] { Message.User("Hi"), Message.User("Read it", new DocumentPart(DocumentPart.Pdf, Png)) },
        };

        var result = ContentParts.TextOnly(request, "openai");

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.UnsupportedContent");
        result.Error.Message.Should().Be("The openai adapter sends text only: a message carries a document (application/pdf) part.");
    }

    [Fact]
    public void Describe_NamesTheKindAndTheMediaType()
    {
        ContentParts.Describe(ImagePart.FromBytes("image/png", Png)).Should().Be("image (image/png)");
        ContentParts.Describe(new TextPart("x")).Should().Be("text");
    }

    [Fact]
    public void UnsupportedContent_IsAValidationError()
    {
        var error = AIErrors.UnsupportedContent("no image");

        error.Code.Should().Be("AI.UnsupportedContent");
        error.Message.Should().Be("no image");
        error.Type.Should().Be(ErrorType.Validation);
    }
}
