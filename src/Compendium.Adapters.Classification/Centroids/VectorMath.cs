// -----------------------------------------------------------------------
// <copyright file="VectorMath.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Classification.Centroids;

/// <summary>
/// The few vector operations the centroids need, in double precision over <see cref="float"/> vectors.
/// </summary>
internal static class VectorMath
{
    /// <summary>Whether <paramref name="vector"/> has <paramref name="dimensions"/> finite values, not all zero.</summary>
    public static bool IsUsable(float[]? vector, int dimensions)
    {
        if (vector is null || vector.Length != dimensions)
        {
            return false;
        }

        var nonZero = false;
        foreach (var value in vector)
        {
            if (!float.IsFinite(value))
            {
                return false;
            }

            nonZero |= value != 0f;
        }

        return nonZero;
    }

    /// <summary>The cosine similarity of two vectors of the same length, neither all zero.</summary>
    public static double Cosine(float[] a, float[] b)
    {
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            normA += (double)a[i] * a[i];
            normB += (double)b[i] * b[i];
        }

        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }

    /// <summary>The normalized mean of the normalized vectors: each example weighs the same, whatever its length.</summary>
    public static float[] Centroid(IReadOnlyList<float[]> vectors, int dimensions)
    {
        var sum = new double[dimensions];
        foreach (var vector in vectors)
        {
            var norm = Norm(vector);
            for (var i = 0; i < dimensions; i++)
            {
                sum[i] += vector[i] / norm;
            }
        }

        var length = Math.Sqrt(sum.Sum(v => v * v));
        return sum.Select(v => (float)(v / length)).ToArray();
    }

    private static double Norm(float[] vector) => Math.Sqrt(vector.Sum(v => (double)v * v));
}
