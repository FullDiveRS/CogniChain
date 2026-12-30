using Cognify.Core;
using CogniChain.Core;
using CogniChain.Memory;

namespace CogniChain.Cognify;

/// <summary>
/// Chat memory that mirrors every turn into the Mind's own memory module, so
/// the offline brain recalls the conversation during its cognitive cycles,
/// while the adapter keeps the ordered transcript for prompt building.
/// </summary>
public sealed class CognifyChatMemory : IChatMemory
{
    private readonly Mind _mind;
    private readonly object _gate = new();
    private readonly List<ChatMessage> _messages = new();

    /// <summary>Creates a memory over the mind.</summary>
    public CognifyChatMemory(Mind mind)
    {
        _mind = mind ?? throw new ArgumentNullException(nameof(mind));
    }

    /// <summary>How many recent turns the adapter keeps for prompt building.</summary>
    public int MaxRecentTurns { get; set; } = 20;

    /// <inheritdoc />
    public IReadOnlyList<ChatMessage> Load()
    {
        lock (_gate) return _messages.Skip(Math.Max(0, _messages.Count - MaxRecentTurns)).ToArray();
    }

    /// <inheritdoc />
    public void Append(ChatMessage message)
    {
        lock (_gate) _messages.Add(message);
        _mind.Memory?.Remember($"{message.Role}: {message.Content}");
    }

    /// <inheritdoc />
    public void Clear()
    {
        // Note: clears the adapter transcript. The mind's own memory module
        // keeps its records (Cognify does not expose a bulk wipe).
        lock (_gate) _messages.Clear();
    }
}
