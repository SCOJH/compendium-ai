// -----------------------------------------------------------------------
// <copyright file="OpenRouterContentPartsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.OpenRouter.Tests.TestSupport;

namespace Compendium.Adapters.OpenRouter.Tests.Services;

/// <summary>
/// This adapter sends text only: a request whose message carries a <see cref="ContentPart"/> (<see cref="Message.Parts"/>)
/// is refused with <c>AI.UnsupportedContent</c> before any HTTP request, never sent without its parts.
/// </summary>
public class OpenRouterContentPartsTests
{
    [Fact]
    public async Task CompleteAsync_WithAnImagePart_IsRefusedBeforeAnyRequest()
    {
        // Arrange
        var (httpClient, handler) = TestFactories.CreateHttpClient();
        var sut = TestFactories.CreateProvider(httpClient);
        var anyRequest = handler.When("*").Respond(HttpStatusCode.OK);
        var request = TestFactories.SimpleCompletionRequest() with
        {
            Messages = [Message.User("What is in this image?", new ImagePart("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }))],
        };

        // Act
        var result = await sut.CompleteAsync(request, CancellationToken.None);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("AI.UnsupportedContent");
        handler.GetMatchCount(anyRequest).Should().Be(0);
    }

    [Fact]
    public async Task StreamCompleteAsync_WithADocumentPart_EndsWithOneFailureBeforeAnyRequest()
    {
        // Arrange
        var (httpClient, handler) = TestFactories.CreateHttpClient();
        var sut = TestFactories.CreateProvider(httpClient);
        var anyRequest = handler.When("*").Respond(HttpStatusCode.OK);
        var request = TestFactories.SimpleCompletionRequest() with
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
        handler.GetMatchCount(anyRequest).Should().Be(0);
    }
}
