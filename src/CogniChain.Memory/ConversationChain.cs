using CogniChain.Core;

namespace CogniChain.Memory;

/// <summary>
/// The classic conversational chain: loads memory, appends the user input,
/// invokes the model, stores both turns, and returns the assistant text.
/// </summary>
public sealed class ConversationChain : IRunnable<IReadOnlyDictionary<string, object?>, string>
{
    private readonly IChatModel _model;
    private readonly IChatMemory _memory;
    private readonly string _inputKey;
    private readonly ChatOptions? _options;

    /// <summary>Creates a conversational chain.</summary>
    /// <param name="model">The chat model to talk to.</param>
    /// <param name="memory">Memory providing conversation history.</param>
    /// <param name="systemPrompt">Optional persistent system instructions.</param>
    /// <param name="inputKey">The variables key holding the user's utterance.</param>
    /// <param name="options">Optional model options.</param>
    public ConversationChain(
        IChatModel model,
        IChatMemory memory,
        string? systemPrompt = null,
        string inputKey = "input",
        ChatOptions? options = null)
    {
        _model = model;
        _memory = memory;
        _inputKey = inputKey;
        _options = options;
        SystemPrompt = systemPrompt;
    }

    /// <summary>The persistent system prompt, if any.</summary>
    public string? SystemPrompt { get; }

    /// <summary>The memory backing the chain.</summary>
    public IChatMemory Memory => _memory;

    /// <inheritdoc />
    public async Task<string> InvokeAsync(
        IReadOnlyDictionary<string, object?> input,
        RunnableConfig? config = null,
        CancellationToken cancellationToken = default)
    {
        if (!input.TryGetValue(_inputKey, out var raw) || raw is null)
            throw new TemplateFormatException($"ConversationChain requires input variable '{_inputKey}'.");

        var userInput = raw.ToString() ?? string.Empty;
        var history = _memory is IVectorRecallMemory vectorMemory
            ? await vectorMemory.LoadIntoAsync(userInput, cancellationToken)
            : _memory.Load();

        var messages = new List<ChatMessage>(history.Count + 2);
        if (!string.IsNullOrEmpty(SystemPrompt)) messages.Add(ChatMessage.System(SystemPrompt));
        messages.AddRange(history);
        messages.Add(ChatMessage.User(userInput));

        var result = await _model.InvokeAsync(
            new ChatRequest(messages, _options is null ? null : new ChatOptions(_options)),
            config,
            cancellationToken);

        _memory.Append(ChatMessage.User(userInput));
        _memory.Append(ChatMessage.Assistant(result.Text));
        return result.Text;
    }
}
