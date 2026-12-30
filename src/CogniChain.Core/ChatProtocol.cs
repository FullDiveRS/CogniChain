using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace CogniChain.Core;

/// <summary>
/// Describes a callable function a model may invoke (native function calling).
/// </summary>
public sealed record ToolDefinition(string Name, string Description, string ParametersJson);

/// <summary>Options that tune a single chat-model request.</summary>
public sealed class ChatOptions
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyMetadata =
        new Dictionary<string, object?>();

    /// <summary>Model identifier override (e.g. "gpt-4o-mini").</summary>
    public string? Model { get; set; }

    /// <summary>Sampling temperature (0..2), where supported.</summary>
    public double? Temperature { get; set; }

    /// <summary>Maximum number of tokens the model may generate.</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>Nucleus sampling parameter, where supported.</summary>
    public double? TopP { get; set; }

    /// <summary>Sequences that end generation early, where supported.</summary>
    public IReadOnlyList<string>? StopSequences { get; set; }

    /// <summary>Functions the model may call (native tool calling).</summary>
    public IReadOnlyList<ToolDefinition>? Tools { get; set; }

    /// <summary>"auto", "none", "required" or a tool name, where supported.</summary>
    public string? ToolChoice { get; set; }

    /// <summary>Provider-specific extension metadata.</summary>
    public IReadOnlyDictionary<string, object?> Metadata { get; set; } = EmptyMetadata;

    /// <summary>Creates an empty options object.</summary>
    public ChatOptions() { }

    /// <summary>Creates options from the values of another instance (used by models to merge defaults).</summary>
    public ChatOptions(ChatOptions source)
    {
        Model = source.Model;
        Temperature = source.Temperature;
        MaxOutputTokens = source.MaxOutputTokens;
        TopP = source.TopP;
        StopSequences = source.StopSequences;
        Tools = source.Tools;
        ToolChoice = source.ToolChoice;
        Metadata = source.Metadata;
    }
}

/// <summary>A chat-model invocation: the conversation so far plus options.</summary>
public sealed class ChatRequest
{
    /// <summary>Creates a request.</summary>
    public ChatRequest(IReadOnlyList<ChatMessage> messages, ChatOptions? options = null)
    {
        Messages = messages ?? throw new ArgumentNullException(nameof(messages));
        Options = options ?? new ChatOptions();
    }

    /// <summary>The conversation so far.</summary>
    public IReadOnlyList<ChatMessage> Messages { get; }

    /// <summary>Request options (never null).</summary>
    public ChatOptions Options { get; }

    /// <summary>The last message with the given role, or null.</summary>
    public ChatMessage? LastMessageOf(ChatRole role)
    {
        for (var i = Messages.Count - 1; i >= 0; i--)
        {
            if (Messages[i].Role == role) return Messages[i];
        }
        return null;
    }

    /// <summary>Convenience: renders the conversation as a plain transcript string.</summary>
    public string ToTranscript()
        => string.Join("\n", Messages.Select(m => $"{m.Role}: {m.Content}"));
}

/// <summary>The complete result of one chat-model call.</summary>
public sealed class ChatResult
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyMetadata =
        new Dictionary<string, object?>();

    /// <summary>Creates a result.</summary>
    public ChatResult(
        ChatMessage message,
        Usage? usage = null,
        string? finishReason = null,
        IReadOnlyDictionary<string, object?>? metadata = null)
    {
        Message = message ?? throw new ArgumentNullException(nameof(message));
        Usage = usage;
        FinishReason = finishReason;
        Metadata = metadata ?? EmptyMetadata;
    }

    /// <summary>The assistant's reply (may include tool calls).</summary>
    public ChatMessage Message { get; }

    /// <summary>Token usage when the provider reports it.</summary>
    public Usage? Usage { get; }

    /// <summary>Why generation stopped ("stop", "tool_calls", "max_tokens", ...).</summary>
    public string? FinishReason { get; }

    /// <summary>Model-specific extras (e.g. chain-of-thought of an offline brain).</summary>
    public IReadOnlyDictionary<string, object?> Metadata { get; }

    /// <summary>The reply text (convenience accessor).</summary>
    public string Text => Message.Content;

    /// <summary>Returns a shallow copy with an extra metadata entry.</summary>
    public ChatResult WithMetadata(string key, object? value)
    {
        var meta = new Dictionary<string, object?>(Metadata) { [key] = value };
        return new ChatResult(Message, Usage, FinishReason, meta);
    }

    /// <summary>Returns a shallow copy with several extra metadata entries.</summary>
    public ChatResult WithMetadata(IEnumerable<KeyValuePair<string, object?>> entries)
    {
        var meta = new Dictionary<string, object?>(Metadata);
        foreach (var (key, value) in entries) meta[key] = value;
        return new ChatResult(Message, Usage, FinishReason, meta);
    }
}

/// <summary>An incremental streaming event from a chat model.</summary>
public sealed class ChatUpdate
{
    private ChatUpdate(string? textDelta, ChatResult? final)
    {
        TextDelta = textDelta;
        Final = final;
    }

    /// <summary>The incremental text, or null for a final event.</summary>
    public string? TextDelta { get; }

    /// <summary>The final complete result, present only on the last event.</summary>
    public ChatResult? Final { get; }

    /// <summary>True when this event carries the final aggregated result.</summary>
    public bool IsFinal => Final is not null;

    /// <summary>Creates a text-delta event.</summary>
    public static ChatUpdate Delta(string text) => new(text, null);

    /// <summary>Creates the final event.</summary>
    public static ChatUpdate FinalResult(ChatResult result) => new(null, result);
}

/// <summary>Shared JSON serializer options for CogniChain parsing (case-insensitive, lenient numbers).</summary>
public static class CogniChainJson
{
    /// <summary>Options used when reading model output (case-insensitive, lenient numbers, enums by name).</summary>
    public static JsonSerializerOptions ReaderOptions { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>Options used when writing JSON (indented, reflection-based resolver for JsonNode rendering).</summary>
    public static JsonSerializerOptions WriterOptions { get; } = new()
    {
        WriteIndented = true,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };
}
