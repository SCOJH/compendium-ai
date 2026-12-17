// -----------------------------------------------------------------------
// <copyright file="BedrockContentPartsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Amazon.BedrockRuntime;
using Compendium.Adapters.Bedrock.Tests.TestSupport;

namespace Compendium.Adapters.Bedrock.Tests.Services;

/// <summary>
/// This adapter sends text only: a request whose message carries a <see cref="ContentPart"/> (<see cref="Message.Parts"/>)
/// is refused with <c>AI.UnsupportedContent</c> before any call to the Bedrock runtime, never sent without its parts.
/// </summary>
public class BedrockContentPartsTests
{
    [Fact]
    public async Task CompleteAsync_WithAnImagePart_IsRefusedBeforeAnyRequest()
    {
        // Arrange
        var client = Substitute.For<IAmazonBedrockRuntime>();
        var sut = BedrockTestFactories.CreateProvider(client);
        var request = BedrockTestFactories.SimpleCompletionRequest() with
        {
            Messages = [Message.User("What is in this image?", new ImagePart("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }))],
        };

        // Act
        var result = await sut.CompleteAsync(request, CancellationToken.None);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.UnsupportedContent");
        client.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task StreamCompleteAsync_WithADocumentPart_EndsWithOneFailureBeforeAnyRequest()
    {
        // Arrange
        var client = Substitute.For<IAmazonBedrockRuntime>();
        var sut = BedrockTestFactories.CreateProvider(client);
        var request = BedrockTestFactories.SimpleCompletionRequest() with
        {
            Messages = [Message.User("Summarise this document.", new DocumentPart(DocumentPart.Pdf, new byte[] { 0x25, 0x50, 0x44, 0x46 }))],
        };

        // Act
        var results = new List<Result<CompletionChunk>>();
        await foreach (var r in sut.StreamCompleteAsync(request, CancellationToken.None))
        {
            results.Add(r);
        }

        // Assert
        results.Should().ContainSingle();
        results[0].IsFailure.Should().BeTrue();
        results[0].Error.Code.Should().Be("AI.UnsupportedContent");
        client.ReceivedCalls().Should().BeEmpty();
    }
}
