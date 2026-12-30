namespace CogniChain.Core;

/// <summary>
/// A chat prompt template: a list of role/message-template pairs rendered into
/// a <see cref="ChatRequest"/>. The LCEL equivalent of LangChain's ChatPromptTemplate.
/// </summary>
public sealed class ChatPromptTemplate : IRunnable<IReadOnlyDictionary<string, object?>, ChatRequest>
{
    private static readonly IReadOnlyDictionary<string, object?> Empty = new Dictionary<string, object?>();

    private readonly List<(ChatRole Role, PromptTemplate Template)> _entries;
    private readonly IReadOnlyDictionary<string, object?> _partials;
    private readonly ChatOptions? _options;

    private ChatPromptTemplate(
        List<(ChatRole Role, PromptTemplate Template)> entries,
        IReadOnlyDictionary<string, object?> partials,
        ChatOptions? options)
    {
        _entries = entries;
        _partials = partials;
        _options = options;
    }

    /// <summary>Creates an empty template (use the Add methods to build it up).</summary>
    public ChatPromptTemplate() : this(new List<(ChatRole, PromptTemplate)>(), Empty, null) { }

    /// <summary>Creates a template from role/template pairs.</summary>
    public static ChatPromptTemplate FromMessages(params (ChatRole Role, string Template)[] messages)
    {
        var prompt = new ChatPromptTemplate();
        foreach (var (role, template) in messages) prompt.Add(role, template);
        return prompt;
    }

    /// <summary>Creates a template from role/template pairs.</summary>
    public static ChatPromptTemplate FromMessages(IReadOnlyList<(ChatRole Role, string Template)> messages)
    {
        var prompt = new ChatPromptTemplate();
        foreach (var (role, template) in messages) prompt.Add(role, template);
        return prompt;
    }

    /// <summary>Every variable referenced by any message template.</summary>
    public IReadOnlyList<string> Variables
        => _entries.SelectMany(e => e.Template.Variables).Distinct().ToArray();

    /// <summary>Adds a message template; returns the same instance for fluent use.</summary>
    public ChatPromptTemplate Add(ChatRole role, string template)
    {
        _entries.Add((role, new PromptTemplate(template)));
        return this;
    }

    /// <summary>Adds a system message template.</summary>
    public ChatPromptTemplate AddSystem(string template) => Add(ChatRole.System, template);

    /// <summary>Adds a user message template.</summary>
    public ChatPromptTemplate AddUser(string template) => Add(ChatRole.User, template);

    /// <summary>Adds an assistant message template.</summary>
    public ChatPromptTemplate AddAssistant(string template) => Add(ChatRole.Assistant, template);

    /// <summary>Returns a copy with pre-bound variables (overridden at format time).</summary>
    public ChatPromptTemplate Partial(params (string Key, object? Value)[] items)
    {
        var merged = new Dictionary<string, object?>(_partials);
        foreach (var (key, value) in Vars.Of(items)) merged[key] = value;
        return new ChatPromptTemplate(new List<(ChatRole, PromptTemplate)>(_entries), merged, _options);
    }

    /// <summary>Renders all message templates.</summary>
    public IReadOnlyList<ChatMessage> Format(IReadOnlyDictionary<string, object?> variables)
    {
        var merged = Merge(_partials, variables);
        var messages = new List<ChatMessage>(_entries.Count);
        foreach (var (role, template) in _entries)
        {
            messages.Add(new ChatMessage(role, template.Format(merged)));
        }
        return messages;
    }

    /// <inheritdoc />
    public Task<ChatRequest> InvokeAsync(
        IReadOnlyDictionary<string, object?> input,
        RunnableConfig? config = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new ChatRequest(Format(input), _options is null ? null : new ChatOptions(_options)));

    private static IReadOnlyDictionary<string, object?> Merge(
        IReadOnlyDictionary<string, object?> first, IReadOnlyDictionary<string, object?> second)
    {
        if (first.Count == 0) return second;
        var merged = new Dictionary<string, object?>(first);
        foreach (var (key, value) in second) merged[key] = value;
        return merged;
    }
}
