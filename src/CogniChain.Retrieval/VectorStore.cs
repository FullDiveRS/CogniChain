using CogniChain.Core;

namespace CogniChain.Retrieval;

/// <summary>One retrieval result: the document and its similarity score.</summary>
public sealed record VectorHit(Document Document, double Score);

/// <summary>Metadata equality filter (all given key/value pairs must match).</summary>
public sealed class VectorFilter
{
    private readonly IReadOnlyDictionary<string, string> _equals;

    /// <summary>Creates a filter from key/value pairs (values compared as strings).</summary>
    public VectorFilter(IReadOnlyDictionary<string, string> equals) => _equals = equals;

    /// <summary>Creates a filter from tuples.</summary>
    public static VectorFilter Of(params (string Key, string Value)[] items)
    {
        var dict = new Dictionary<string, string>(items.Length);
        foreach (var (key, value) in items) dict[key] = value;
        return new VectorFilter(dict);
    }

    /// <summary>True when the document passes the filter.</summary>
    public bool Matches(Document document)
    {
        foreach (var (key, value) in _equals)
        {
            if (!document.Metadata.TryGetValue(key, out var actual)
                || !string.Equals(actual?.ToString(), value, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }
}

/// <summary>A similarity index over embedded documents.</summary>
public interface IVectorStore
{
    /// <summary>Number of stored vectors.</summary>
    int Count { get; }

    /// <summary>Adds documents with their embedding vectors (parallel arrays).</summary>
    Task AddAsync(
        IReadOnlyList<Document> documents,
        IReadOnlyList<float[]> vectors,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the top-k most similar documents.</summary>
    Task<IReadOnlyList<VectorHit>> SearchAsync(
        float[] query,
        int topK = 4,
        VectorFilter? filter = null,
        CancellationToken cancellationToken = default);

    /// <summary>Removes everything.</summary>
    void Clear();
}

/// <summary>Exact-search in-memory vector store (cosine similarity, metadata filtering).</summary>
public sealed class InMemoryVectorStore : IVectorStore
{
    private readonly object _gate = new();
    private readonly List<(Document Document, float[] Vector)> _entries = new();

    /// <inheritdoc />
    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    /// <inheritdoc />
    public Task AddAsync(
        IReadOnlyList<Document> documents,
        IReadOnlyList<float[]> vectors,
        CancellationToken cancellationToken = default)
    {
        if (documents.Count != vectors.Count)
            throw new ArgumentException($"Document/vector count mismatch: {documents.Count} vs {vectors.Count}.");
        lock (_gate)
        {
            for (var i = 0; i < documents.Count; i++) _entries.Add((documents[i], vectors[i]));
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<VectorHit>> SearchAsync(
        float[] query,
        int topK = 4,
        VectorFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        var hits = new List<VectorHit>();
        lock (_gate)
        {
            foreach (var (document, vector) in _entries)
            {
                if (filter is not null && !filter.Matches(document)) continue;
                hits.Add(new VectorHit(document, VectorMath.CosineSimilarity(query, vector)));
            }
        }
        var top = hits.OrderByDescending(h => h.Score).Take(Math.Max(1, topK)).ToArray();
        return Task.FromResult<IReadOnlyList<VectorHit>>(top);
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_gate) _entries.Clear();
    }
}
