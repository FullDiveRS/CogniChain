using CogniChain.Core;

namespace CogniChain.Memory;

/// <summary>
/// Extended memory that can recall semantically relevant turns for a given
/// query (implemented by vector-backed memories, e.g. in CogniChain.Retrieval).
/// Chains detect this capability and pass the user's utterance to the recall.
/// </summary>
public interface IVectorRecallMemory : IChatMemory
{
    /// <summary>Loads relevant history (recall + recent) for the given query.</summary>
    Task<IReadOnlyList<ChatMessage>> LoadIntoAsync(string query, CancellationToken cancellationToken = default);
}
