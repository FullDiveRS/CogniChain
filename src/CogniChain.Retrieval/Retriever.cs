using CogniChain.Core;

namespace CogniChain.Retrieval;

/// <summary>
/// Embeds a query and returns the most relevant documents — a runnable
/// (LangChain Retriever equivalent) usable anywhere in a chain.
/// </summary>
public sealed class Retriever : IRunnable<string, IReadOnlyList<Document>>
{
    private readonly IEmbedder _embedder;
    private readonly IVectorStore _store;

    /// <summary>Creates a retriever.</summary>
    public Retriever(IEmbedder embedder, IVectorStore store, int topK = 4, VectorFilter? filter = null, string? name = null)
    {
        _embedder = embedder ?? throw new ArgumentNullException(nameof(embedder));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        TopK = topK;
        Filter = filter;
        Name = name ?? "retriever";
    }

    /// <summary>How many documents each query returns.</summary>
    public int TopK { get; set; }

    /// <summary>Optional metadata filter applied at query time.</summary>
    public VectorFilter? Filter { get; set; }

    /// <summary>The name recorded in traces.</summary>
    public string Name { get; }

    /// <summary>The underlying vector store.</summary>
    public IVectorStore Store => _store;

    /// <summary>The embedder used for queries.</summary>
    public IEmbedder Embedder => _embedder;

    /// <summary>Searches and returns hits with scores.</summary>
    public async Task<IReadOnlyList<VectorHit>> SearchAsync(
        string query, CancellationToken cancellationToken = default)
    {
        var vector = await _embedder.EmbedAsync(query, cancellationToken);
        return await _store.SearchAsync(vector, TopK, Filter, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Document>> InvokeAsync(
        string input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var hits = await SearchAsync(input, cancellationToken);
        return hits.Select(h => h.Document).ToArray();
    }
}
