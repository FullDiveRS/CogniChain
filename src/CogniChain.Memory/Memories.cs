using CogniChain.Core;

namespace CogniChain.Memory;

/// <summary>
/// Remembers conversation turns so agents and chains can stay coherent across
/// calls — the LangChain ChatMemory equivalent.
/// </summary>
public interface IChatMemory
{
    /// <summary>The messages to inject into the next model call (system + history).</summary>
    IReadOnlyList<ChatMessage> Load();

    /// <summary>Stores one conversation message (user, assistant or tool).</summary>
    void Append(ChatMessage message);

    /// <summary>Forgets everything.</summary>
    void Clear();
}

/// <summary>Remembers the entire conversation, every turn, forever.</summary>
public sealed class ConversationBufferMemory : IChatMemory
{
    private readonly object _gate = new();
    private readonly List<ChatMessage> _messages = new();

    /// <inheritdoc />
    public IReadOnlyList<ChatMessage> Load()
    {
        lock (_gate) return _messages.ToArray();
    }

    /// <inheritdoc />
    public void Append(ChatMessage message)
    {
        lock (_gate) _messages.Add(message);
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_gate) _messages.Clear();
    }
}

/// <summary>Keeps only the most recent turns (cheap, bounded memory).</summary>
public sealed class ConversationWindowMemory : IChatMemory
{
    private readonly object _gate = new();
    private readonly List<ChatMessage> _messages = new();

    /// <summary>Creates a windowed memory.</summary>
    public ConversationWindowMemory(int keepLast = 6)
    {
        if (keepLast < 1) throw new ArgumentOutOfRangeException(nameof(keepLast));
        KeepLast = keepLast;
    }

    /// <summary>How many recent messages are kept.</summary>
    public int KeepLast { get; }

    /// <inheritdoc />
    public IReadOnlyList<ChatMessage> Load()
    {
        lock (_gate) return _messages.Skip(Math.Max(0, _messages.Count - KeepLast)).ToArray();
    }

    /// <inheritdoc />
    public void Append(ChatMessage message)
    {
        lock (_gate) _messages.Add(message);
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_gate) _messages.Clear();
    }
}

/// <summary>
/// Keeps as many recent turns as fit into an approximate token budget
/// (≈ chars/4, the usual rough estimate for English text).
/// </summary>
public sealed class TokenBufferMemory : IChatMemory
{
    private readonly Func<string, int> _estimate;
    private readonly object _gate = new();
    private readonly List<ChatMessage> _messages = new();

    /// <summary>Creates a token-budgeted memory.</summary>
    public TokenBufferMemory(int maxTokens = 2000, Func<string, int>? tokenEstimator = null)
    {
        if (maxTokens < 1) throw new ArgumentOutOfRangeException(nameof(maxTokens));
        MaxTokens = maxTokens;
        _estimate = tokenEstimator ?? (text => Math.Max(1, (text.Length + 3) / 4));
    }

    /// <summary>The approximate token budget of loaded history.</summary>
    public int MaxTokens { get; }

    /// <inheritdoc />
    public IReadOnlyList<ChatMessage> Load()
    {
        lock (_gate)
        {
            var budget = 0;
            var start = _messages.Count;
            for (var i = _messages.Count - 1; i >= 0; i--)
            {
                var cost = _estimate(_messages[i].Content);
                if (budget + cost > MaxTokens && start < _messages.Count) break;
                budget += cost;
                start = i;
            }
            return _messages.Skip(start).ToArray();
        }
    }

    /// <inheritdoc />
    public void Append(ChatMessage message)
    {
        lock (_gate) _messages.Add(message);
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_gate) _messages.Clear();
    }
}

/// <summary>
/// Rolling-summary memory: once the raw transcript grows past the configured
/// turn threshold, older turns are distilled into a running summary by a model,
/// and only the summary plus recent turns are loaded.
/// </summary>
public sealed class SummaryChatMemory : IChatMemory
{
    private readonly IChatModel _summarizer;
    private readonly object _gate = new();
    private readonly List<ChatMessage> _messages = new();
    private string _summary = string.Empty;

    /// <summary>Creates a summary memory.</summary>
    public SummaryChatMemory(IChatModel summarizer, int thresholdTurns = 12)
    {
        _summarizer = summarizer ?? throw new ArgumentNullException(nameof(summarizer));
        if (thresholdTurns < 2) throw new ArgumentOutOfRangeException(nameof(thresholdTurns));
        ThresholdTurns = thresholdTurns;
    }

    /// <summary>How many raw turns are tolerated before summarization kicks in.</summary>
    public int ThresholdTurns { get; }

    /// <summary>The current rolling summary (empty until first summarization).</summary>
    public string CurrentSummary
    {
        get { lock (_gate) return _summary; }
    }

    /// <inheritdoc />
    public IReadOnlyList<ChatMessage> Load()
    {
        lock (_gate) MaybeSummarize();
        var messages = new List<ChatMessage>();
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(_summary))
                messages.Add(ChatMessage.System("Summary of the conversation so far:\n" + _summary));
            messages.AddRange(_messages);
        }
        return messages;
    }    /// <inheritdoc />
    public void Append(ChatMessage message)
    {
        lock (_gate) _messages.Add(message);
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_gate)
        {
            _messages.Clear();
            _summary = string.Empty;
        }
    }

    private void MaybeSummarize()
    {
        if (_messages.Count < ThresholdTurns) return;
        var keepFrom = ThresholdTurns / 2;
        var toSummarize = _messages.Take(keepFrom).ToList();
        if (toSummarize.Count == 0) return;

        var transcript = string.Join("\n", toSummarize.Select(m => $"{m.Role}: {m.Content}"));
        var prompt = "Summarize the key facts, decisions and open questions of this conversation segment "
                     + "in at most 120 words. Merge with the existing summary when present.\n"
                     + (string.IsNullOrEmpty(_summary) ? "" : "Existing summary:\n" + _summary + "\n")
                     + "Segment:\n" + transcript;

        var request = new ChatRequest(new[] { ChatMessage.User(prompt) });
        var result = _summarizer.Invoke(request);
        _summary = result.Text.Trim();
        _messages.RemoveRange(0, keepFrom);
    }
}
