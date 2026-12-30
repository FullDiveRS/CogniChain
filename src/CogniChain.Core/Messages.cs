namespace CogniChain.Core;

/// <summary>The role of a participant in a chat conversation.</summary>
public enum ChatRole
{
    /// <summary>Instructions that shape the assistant's behaviour.</summary>
    System,

    /// <summary>The human user.</summary>
    User,

    /// <summary>The AI assistant.</summary>
    Assistant,

    /// <summary>The result of a tool execution, fed back to the model.</summary>
    Tool
}

/// <summary>A single named argument of a tool call requested by a model.</summary>
public sealed record ToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>
/// One message in a chat conversation. Create instances through the static
/// factories (<see cref="System"/>, <see cref="User"/>, <see cref="Assistant"/>,
/// <see cref="Tool"/>) or the constructor.
/// </summary>
public sealed class ChatMessage
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyMetadata =
        new Dictionary<string, object?>();

    /// <summary>Creates a message.</summary>
    public ChatMessage(
        ChatRole role,
        string content,
        string? name = null,
        string? toolCallId = null,
        IReadOnlyList<ToolCall>? toolCalls = null,
        IReadOnlyDictionary<string, object?>? metadata = null)
    {
        Role = role;
        Content = content ?? throw new ArgumentNullException(nameof(content));
        Name = name;
        ToolCallId = toolCallId;
        ToolCalls = toolCalls;
        Metadata = metadata ?? EmptyMetadata;
    }

    /// <summary>Who produced this message.</summary>
    public ChatRole Role { get; }

    /// <summary>The message text (for tool messages, the tool output).</summary>
    public string Content { get; }

    /// <summary>Optional display / routing name (e.g. the tool name).</summary>
    public string? Name { get; }

    /// <summary>For tool messages: the id of the tool call this message answers.</summary>
    public string? ToolCallId { get; }

    /// <summary>For assistant messages: tool calls the model requested.</summary>
    public IReadOnlyList<ToolCall>? ToolCalls { get; }

    /// <summary>Free-form metadata (e.g. chain-of-thought steps from an offline brain).</summary>
    public IReadOnlyDictionary<string, object?> Metadata { get; }

    /// <summary>Creates a system (instruction) message.</summary>
    public static ChatMessage System(string content, string? name = null) => new(ChatRole.System, content, name);

    /// <summary>Creates a user message.</summary>
    public static ChatMessage User(string content, string? name = null) => new(ChatRole.User, content, name);

    /// <summary>Creates an assistant message.</summary>
    public static ChatMessage Assistant(string content, string? name = null) => new(ChatRole.Assistant, content, name);

    /// <summary>Creates an assistant message that requests tool calls.</summary>
    public static ChatMessage AssistantWithToolCalls(IReadOnlyList<ToolCall> toolCalls, string content = "")
        => new(ChatRole.Assistant, content, toolCalls: toolCalls);

    /// <summary>Creates a tool-result message answering <paramref name="toolCallId"/>.</summary>
    public static ChatMessage Tool(string content, string toolCallId, string? toolName = null)
        => new(ChatRole.Tool, content, name: toolName, toolCallId: toolCallId);

    /// <inheritdoc />
    public override string ToString() => $"{Role}: {Content}";
}

/// <summary>Token usage of one model call.</summary>
public sealed record Usage(int InputTokens, int OutputTokens)
{
    /// <summary>Total tokens consumed by the call.</summary>
    public int TotalTokens => InputTokens + OutputTokens;

    /// <summary>An empty usage report.</summary>
    public static Usage Zero { get; } = new(0, 0);
}
