namespace CogniChain.Core;

/// <summary>
/// A few-shot chat prompt: optional system instruction, a set of example
/// conversations rendered verbatim, then the real (templated) user message.
/// </summary>
public sealed class FewShotChatPromptTemplate : IRunnable<IReadOnlyDictionary<string, object?>, ChatRequest>
{
    private readonly PromptTemplate? _system;
    private readonly IReadOnlyList<IReadOnlyList<ChatMessage>> _examples;
    private readonly PromptTemplate _user;
    private readonly ChatOptions? _options;

    /// <summary>Creates a few-shot prompt.</summary>
    public FewShotChatPromptTemplate(
        string? systemTemplate,
        IReadOnlyList<IReadOnlyList<ChatMessage>> examples,
        string userTemplate,
        ChatOptions? options = null)
    {
        _system = systemTemplate is null ? null : new PromptTemplate(systemTemplate);
        _examples = examples ?? throw new ArgumentNullException(nameof(examples));
        _user = new PromptTemplate(userTemplate);
        _options = options;
    }

    /// <summary>Renders system + examples + user message.</summary>
    public IReadOnlyList<ChatMessage> Format(IReadOnlyDictionary<string, object?> variables)
    {
        var messages = new List<ChatMessage>();
        if (_system is not null) messages.Add(ChatMessage.System(_system.Format(variables)));
        foreach (var example in _examples) messages.AddRange(example);
        messages.Add(ChatMessage.User(_user.Format(variables)));
        return messages;
    }

    /// <inheritdoc />
    public Task<ChatRequest> InvokeAsync(
        IReadOnlyDictionary<string, object?> input,
        RunnableConfig? config = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new ChatRequest(Format(input), _options is null ? null : new ChatOptions(_options)));
}
