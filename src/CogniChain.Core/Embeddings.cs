namespace CogniChain.Core;

/// <summary>Vector math helpers shared by embedders and vector stores.</summary>
public static class VectorMath
{
    /// <summary>Computes cosine similarity in [-1, 1]. Zero vectors give 0.</summary>
    public static double CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length != b.Length) throw new ArgumentException($"Vector lengths differ: {a.Length} vs {b.Length}.");
        var dot = 0d;
        var normA = 0d;
        var normB = 0d;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            normA += (double)a[i] * a[i];
            normB += (double)b[i] * b[i];
        }
        if (normA <= double.Epsilon || normB <= double.Epsilon) return 0d;
        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }
}

/// <summary>
/// Turns text into embedding vectors (the LangChain Embeddings equivalent).
/// Implemented by OpenAI, Cognify (offline) and Mock providers.
/// </summary>
public interface IEmbedder
{
    /// <summary>Dimensionality of the produced vectors.</summary>
    int Dimensions { get; }

    /// <summary>Embeds one text.</summary>
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>Embeds a batch of texts. Default: sequential <see cref="EmbedAsync"/>.</summary>
    async Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        var vectors = new List<float[]>(texts.Count);
        foreach (var text in texts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            vectors.Add(await EmbedAsync(text, cancellationToken));
        }
        return vectors;
    }
}

/// <summary>Convenience extensions for class-typed embedders (interface default methods are only reachable through the interface type).</summary>
public static class EmbedderExtensions
{
    /// <summary>Embeds a batch of texts.</summary>
    public static Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        this IEmbedder embedder, IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
        => embedder.EmbedBatchAsync(texts, cancellationToken);
}

/// <summary>
/// A deterministic, dependency-free embedder for tests and offline use:
/// hashes character bigrams into a fixed-size normalized vector.
/// </summary>
public sealed class MockEmbedder : IEmbedder
{
    /// <summary>Creates a mock embedder with the given dimensionality.</summary>
    public MockEmbedder(int dimensions = 256)
    {
        if (dimensions < 8) throw new ArgumentOutOfRangeException(nameof(dimensions));
        Dimensions = dimensions;
    }

    /// <inheritdoc />
    public int Dimensions { get; }

    /// <inheritdoc />
    public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        var vector = new float[Dimensions];
        var normalized = (text ?? string.Empty).ToLowerInvariant();
        for (var i = 0; i < normalized.Length - 1; i++)
        {
            var gram = normalized.Substring(i, 2);
            var index = (int)(Fnv1a(gram) % (uint)Dimensions);
            vector[index] += 1f;
        }
        // L2-normalize so cosine similarity reduces to a dot product.
        var norm = Math.Sqrt(vector.Sum(v => (double)v * v));
        if (norm > double.Epsilon)
        {
            for (var i = 0; i < vector.Length; i++) vector[i] = (float)(vector[i] / norm);
        }
        return Task.FromResult(vector);
    }

    private static uint Fnv1a(string text)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var c in text)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return hash;
        }
    }
}
