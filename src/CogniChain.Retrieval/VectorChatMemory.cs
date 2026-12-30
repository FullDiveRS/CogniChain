using CogniChain.Core;
using CogniChain.Memory;

namespace CogniChain.Retrieval;

/// <summary>
/// Semantic chat memory: stores every turn in a vector store and loads both
/// the most recent turns and the semantically most relevant earlier turns —
/// useful for long-lived agents where a plain window forgets too much.
/// </summary>
public sealed class VectorChatMemory : IVectorRecallMemory
{
    private readonly IEmbedder _embedder;
    private readonly IVectorStore _store;
    private readonly object _gate = new();
    private readonly List<ChatMessage> _recent = new();
    private int _sequence;

    /// <summary>Creates a vector-backed chat memory.</summary>
    /// <param name="embedder">Embeds turns for the store.</param>
    /// <param name="store">Vector store holding all past turns.</param>
    /// <param name="relevantCount">How many semantically relevant earlier turns to recall.</param>
    /// <param name="recentCount">How many most-recent turns to always include.</param>
    public VectorChatMemory(IEmbedder embedder, IVectorStore store, int relevantCount = 3, int recentCount = 4)
    {
        _embedder = embedder ?? throw new ArgumentNullException(nameof(embedder));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        RelevantCount = relevantCount;
        RecentCount = recentCount;
    }

    /// <summary>How many semantically relevant earlier turns are recalled.</summary>
    public int RelevantCount { get; set; }

    /// <summary>How many most-recent turns are always included.</summary>
    public int RecentCount { get; set; }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChatMessage>> LoadIntoAsync(string query, CancellationToken ct = default)
    {
        IReadOnlyList<ChatMessage> recent;
        lock (_gate) recent = _recent.Skip(Math.Max(0, _recent.Count - RecentCount)).ToArray();

        var recentIds = recent.Select(m => m.ToolCallId).Where(id => id is not null).ToHashSet();
        var relevant = new List<ChatMessage>();
        if (RelevantCount > 0 && _store.Count > recent.Count)
        {
            var vector = await _embedder.EmbedAsync(query, ct);
            var hits = await _store.SearchAsync(vector, RelevantCount + recent.Count, null, ct);
            foreach (var hit in hits)
            {
                var id = hit.Document.Metadata.TryGetValue("turn_id", out var v) ? v?.ToString() : null;
                if (id is null || recentIds.Contains(id)) continue;
                relevant.Add(new ChatMessage(ChatRole.Assistant, hit.Document.Text, toolCallId: id));
            }
        }

        var messages = new List<ChatMessage>(relevant.Count + recent.Count);
        messages.AddRange(relevant);
        messages.AddRange(recent);
        return messages;
    }

    /// <inheritdoc />
    public IReadOnlyList<ChatMessage> Load()
    {
        lock (_gate) return _recent.ToArray();
    }

    /// <inheritdoc />
    public void Append(ChatMessage message)
    {
        var id = Guid.NewGuid().ToString("N");
        var metadata = new Dictionary<string, object?>
        {
            ["role"] = message.Role.ToString(),
            ["turn_id"] = id,
            ["seq"] = Interlocked.Increment(ref _sequence),
        };
        lock (_gate) _recent.Add(new ChatMessage(message.Role, message.Content, name: message.Name, toolCallId: id, metadata: message.Metadata));

        // Index asynchronously-in-spirit but synchronously here: embedders used
        // in memory must be fast (mock / local). Fire-and-forget would leak.
        var vector = _embedder.EmbedAsync(message.Content).GetAwaiter().GetResult();
        _store.AddAsync(new[] { new Document(message.Content, metadata) }, new[] { vector }).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_gate)
        {
            _recent.Clear();
            _store.Clear();
        }
    }
}
