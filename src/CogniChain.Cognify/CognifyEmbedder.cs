using Cognify.Core;
using Cognify.Embeddings;
using CogniChain.Core;
using CogniChain.Retrieval;

namespace CogniChain.Cognify;

/// <summary>
/// Embeddings backed by the Mind's built-in offline embedding module
/// (hashed n-gram feature hashing — no network, no API keys).
/// </summary>
public sealed class CognifyEmbedder : IEmbedder
{
    private readonly EmbeddingModule _module;

    /// <summary>Creates an embedder over the mind's semantic memory module.</summary>
    public CognifyEmbedder(Mind mind)
    {
        _module = mind.SemanticMemory
            ?? throw new InvalidOperationException(
                "The mind was built without embeddings. Enable them with MindBuilder.WithEmbeddings().");
    }

    /// <inheritdoc />
    public int Dimensions => _module.Model.Dimensions;

    /// <inheritdoc />
    public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
        => Task.FromResult(ToFloats(_module.Embed(text)));

    private static float[] ToFloats(double[] vector)
    {
        var result = new float[vector.Length];
        for (var i = 0; i < vector.Length; i++) result[i] = (float)vector[i];
        return result;
    }
}

/// <summary>
/// Vector store backed by the Mind's built-in <c>EmbeddingStore</c> — the same
/// semantic memory the mind itself uses, so documents indexed for RAG are also
/// available to the brain during its cognitive cycles.
/// </summary>
public sealed class CognifyVectorStore : IVectorStore
{
    private readonly EmbeddingStore _store;

    /// <summary>Creates a store over the mind's semantic memory.</summary>
    public CognifyVectorStore(Mind mind)
    {
        _store = mind.SemanticMemory?.Store
            ?? throw new InvalidOperationException(
                "The mind was built without embeddings. Enable them with MindBuilder.WithEmbeddings().");
    }

    /// <summary>Creates a store over an explicit embedding store.</summary>
    public CognifyVectorStore(EmbeddingStore store) => _store = store;

    /// <inheritdoc />
    public int Count => _store.Count;

    /// <inheritdoc />
    public Task AddAsync(
        IReadOnlyList<Document> documents,
        IReadOnlyList<float[]> vectors,
        CancellationToken cancellationToken = default)
    {
        if (documents.Count != vectors.Count)
            throw new ArgumentException($"Document/vector count mismatch: {documents.Count} vs {vectors.Count}.");
        for (var i = 0; i < documents.Count; i++)
        {
            _store.Add(documents[i].Text, ToDoubles(vectors[i]), TagFor(documents[i]));
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<VectorHit>> SearchAsync(
        float[] query, int topK = 4, VectorFilter? filter = null, CancellationToken cancellationToken = default)
    {
        var hits = new List<VectorHit>();
        foreach (var (entry, similarity) in _store.Search(ToDoubles(query), topK, minSimilarity: 0.01))
        {
            var document = new Document(entry.Text, new Dictionary<string, object?>
            {
                ["tag"] = entry.Tag,
                ["indexed_at"] = entry.CreatedAt,
            });
            if (filter is not null && !filter.Matches(document)) continue;
            hits.Add(new VectorHit(document, similarity));
        }
        return Task.FromResult<IReadOnlyList<VectorHit>>(hits);
    }

    /// <inheritdoc />
    public void Clear() => _store.Clear();

    private static string TagFor(Document document)
        => document.Metadata.TryGetValue("title", out var title) && title is not null
            ? title.ToString() ?? string.Empty
            : string.Empty;

    private static double[] ToDoubles(float[] vector)
    {
        var result = new double[vector.Length];
        for (var i = 0; i < vector.Length; i++) result[i] = vector[i];
        return result;
    }
}
