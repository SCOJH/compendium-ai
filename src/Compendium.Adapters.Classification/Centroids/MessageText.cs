// -----------------------------------------------------------------------
// <copyright file="MessageText.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Classification.Centroids;

/// <summary>
/// The message as it is embedded, the same at training and at classification.
/// </summary>
internal static class MessageText
{
    /// <summary>
    /// The message trimmed and cut to <paramref name="maxCharacters"/>, without splitting a surrogate pair.
    /// </summary>
    public static string Truncate(string message, int maxCharacters)
    {
        var text = message.Trim();
        if (text.Length <= maxCharacters)
        {
            return text;
        }

        var length = char.IsHighSurrogate(text[maxCharacters - 1]) ? maxCharacters - 1 : maxCharacters;
        return text[..length];
    }
}
