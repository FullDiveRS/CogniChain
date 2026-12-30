using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using CogniChain.Core;

namespace CogniChain.Providers.Anthropic;

/// <summary>
/// Chat model backed by the Anthropic Messages API (Claude). Supports native
/// tool calling (tool_use / tool_result blocks) and SSE streaming.
/// </summary>
public sealed class AnthropicChatModel : ChatModelBase
{
    private const int DefaultMaxTokens = 1024;

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly string _apiVersion;

    /// <summary>Creates an Anthropic chat model.</summary>
    /// <param name="apiKey">The Anthropic API key (sk-ant-...).</param>
    /// <param name="model">Model id, e.g. "claude-3-5-sonnet-latest".</param>
    /// <param name="apiVersion">API version header value.</param>
    /// <param name="baseUrl">Override the API base URL.</param>
    /// <param name="httpHandler">Optional handler (tests inject a fake transport).</param>
    public AnthropicChatModel(
        string apiKey,
        string model = "claude-3-5-sonnet-latest",
        string apiVersion = "2023-06-01",
        string? baseUrl = null,
        HttpMessageHandler? httpHandler = null)
    {
        _apiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _apiVersion = apiVersion ?? throw new ArgumentNullException(nameof(apiVersion));
        _baseUrl = (baseUrl ?? "https://api.anthropic.com").TrimEnd('/') + "/";
        _http = httpHandler is null ? new HttpClient() : new HttpClient(httpHandler, disposeHandler: true);
        _http.Timeout = TimeSpan.FromMinutes(2);
    }

    /// <inheritdoc />
    public override string ModelName => _model;

    /// <inheritdoc />
    protected override async Task<ChatResult> GenerateCoreAsync(
        ChatRequest request, RunnableConfig? config, CancellationToken cancellationToken)
    {
        var body = BuildRequestBody(request, stream: false);
        using var response = await PostAsync("v1/messages", body, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new CogniChainException($"Anthropic request failed ({(int)response.StatusCode}): {Excerpt(text)}");

        var root = JsonNode.Parse(text)?.AsObject()
            ?? throw new CogniChainException("Anthropic returned an empty response body.");

        var contentBuilder = new StringBuilder();
        var toolCalls = new List<ToolCall>();
        if (root["content"] is JsonArray blocks)
        {
            foreach (var block in blocks)
            {
                if (block is not JsonObject blockObject) continue;
                switch ((string?)blockObject["type"])
                {
                    case "text" when (string?)blockObject["text"] is { } textBlock:
                        contentBuilder.Append(textBlock);
                        break;
                    case "tool_use" when (string?)blockObject["id"] is { } id:
                        toolCalls.Add(new ToolCall(
                            id,
                            (string?)blockObject["name"] ?? string.Empty,
                            blockObject["input"]?.ToJsonString() ?? "{}"));
                        break;
                }
            }
        }

        var message = toolCalls.Count > 0
            ? ChatMessage.AssistantWithToolCalls(toolCalls, contentBuilder.ToString())
            : ChatMessage.Assistant(contentBuilder.ToString());
        var usage = ParseUsage(root["usage"]);
        return new ChatResult(message, usage, MapStopReason((string?)root["stop_reason"]));
    }

    /// <inheritdoc />
    public override async IAsyncEnumerable<ChatUpdate> Stream(
        ChatRequest request,
        RunnableConfig? config = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var body = BuildRequestBody(request, stream: true);
        using var response = await PostAsync("v1/messages", body, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new CogniChainException($"Anthropic streaming request failed ({(int)response.StatusCode}): {Excerpt(error)}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var contentBuilder = new StringBuilder();
        var toolArguments = new Dictionary<int, StringBuilder>();
        var toolIdentity = new Dictionary<int, (string Id, string Name)>();
        int? inputTokens = null;
        int? outputTokens = null;
        string? stopReason = null;

        await foreach (var payload in Sse.ReadDataAsync(stream, cancellationToken))
        {
            var evt = JsonNode.Parse(payload)?.AsObject();
            if (evt is null) continue;

            switch ((string?)evt["type"])
            {
                case "message_start":
                    inputTokens = evt["message"]?["usage"]?["input_tokens"]?.GetValue<int?>();
                    break;

                case "content_block_start":
                {
                    var index = evt["index"]?.GetValue<int?>() ?? 0;
                    var block = evt["content_block"]?.AsObject();
                    if (block is not null && (string?)block["type"] == "tool_use")
                    {
                        toolIdentity[index] = ((string?)block["id"] ?? Guid.NewGuid().ToString("N"),
                            (string?)block["name"] ?? string.Empty);
                        toolArguments[index] = new StringBuilder();
                    }
                    break;
                }

                case "content_block_delta":
                {
                    var index = evt["index"]?.GetValue<int?>() ?? 0;
                    var delta = evt["delta"]?.AsObject();
                    switch ((string?)delta?["type"])
                    {
                        case "text_delta" when (string?)delta["text"] is { } text:
                            contentBuilder.Append(text);
                            yield return ChatUpdate.Delta(text);
                            break;
                        case "input_json_delta" when (string?)delta["partial_json"] is { } partial:
                            toolArguments.TryGetValue(index, out var sb);
                            (toolArguments[index] = sb ?? new StringBuilder()).Append(partial);
                            break;
                    }
                    break;
                }

                case "message_delta":
                    stopReason = (string?)evt["delta"]?["stop_reason"] ?? stopReason;
                    outputTokens = evt["usage"]?["output_tokens"]?.GetValue<int?>() ?? outputTokens;
                    break;

                case "error":
                    throw new CogniChainException(
                        $"Anthropic stream error: {(string?)evt["error"]?["message"] ?? "unknown"}");
            }
        }

        var toolCalls = toolIdentity.Count == 0
            ? null
            : toolIdentity.OrderBy(kv => kv.Key)
                .Select(kv => new ToolCall(kv.Value.Id, kv.Value.Name,
                    toolArguments.TryGetValue(kv.Key, out var sb) ? sb.ToString() : "{}"))
                .ToList();
        var finalMessage = toolCalls is { Count: > 0 }
            ? ChatMessage.AssistantWithToolCalls(toolCalls, contentBuilder.ToString())
            : ChatMessage.Assistant(contentBuilder.ToString());
        var usage = inputTokens is null && outputTokens is null ? null : new Usage(inputTokens ?? 0, outputTokens ?? 0);
        yield return ChatUpdate.FinalResult(new ChatResult(finalMessage, usage, MapStopReason(stopReason) ?? "stop"));
    }

    private JsonObject BuildRequestBody(ChatRequest request, bool stream)
    {
        var systemText = string.Join("\n\n", request.Messages
            .Where(m => m.Role == ChatRole.System)
            .Select(m => m.Content));

        var messages = new JsonArray();
        foreach (var entry in BuildConversationBlocks(request.Messages))
        {
            messages.Add(new JsonObject
            {
                ["role"] = entry.Role,
                ["content"] = entry.Blocks,
            });
        }

        var body = new JsonObject
        {
            ["model"] = request.Options.Model ?? _model,
            ["max_tokens"] = request.Options.MaxOutputTokens ?? DefaultMaxTokens,
            ["messages"] = messages,
            ["stream"] = stream,
        };

        if (!string.IsNullOrEmpty(systemText)) body["system"] = systemText;
        if (request.Options.Temperature is { } t) body["temperature"] = t;
        if (request.Options.TopP is { } p) body["top_p"] = p;
        if (request.Options.StopSequences is { } stop && stop.Count > 0)
            body["stop_sequences"] = new JsonArray(stop.Select(s => JsonValue.Create(s)!).ToArray());

        if (request.Options.Tools is { } tools && tools.Count > 0)
        {
            var toolArray = new JsonArray();
            foreach (var tool in tools)
            {
                toolArray.Add(new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["input_schema"] = JsonNode.Parse(tool.ParametersJson)
                        ?? throw new CogniChainException($"Tool '{tool.Name}' has invalid parameters JSON."),
                });
            }
            body["tools"] = toolArray;
            body["tool_choice"] = new JsonObject { ["type"] = "auto" };
        }

        return body;
    }

    internal static IReadOnlyList<ConversationTurn> BuildConversationBlocks(IReadOnlyList<ChatMessage> messages)
    {
        var turns = new List<ConversationTurn>();
        foreach (var message in messages)
        {
            switch (message.Role)
            {
                case ChatRole.System:
                    continue; // handled as the top-level system parameter

                case ChatRole.User:
                    AppendBlock(turns, "user", new JsonObject { ["type"] = "text", ["text"] = message.Content });
                    break;

                case ChatRole.Assistant:
                {
                    var hasToolCalls = message.ToolCalls is { Count: > 0 };
                    if (!string.IsNullOrEmpty(message.Content))
                        AppendBlock(turns, "assistant", new JsonObject { ["type"] = "text", ["text"] = message.Content });
                    if (hasToolCalls)
                    {
                        foreach (var call in message.ToolCalls!)
                        {
                            AppendBlock(turns, "assistant", new JsonObject
                            {
                                ["type"] = "tool_use",
                                ["id"] = call.Id,
                                ["name"] = call.Name,
                                ["input"] = JsonNode.Parse(call.ArgumentsJson) ?? new JsonObject(),
                            });
                        }
                    }
                    if (!hasToolCalls && string.IsNullOrEmpty(message.Content))
                        AppendBlock(turns, "assistant", new JsonObject { ["type"] = "text", ["text"] = string.Empty });
                    break;
                }

                case ChatRole.Tool:
                    AppendBlock(turns, "user", new JsonObject
                    {
                        ["type"] = "tool_result",
                        ["tool_use_id"] = message.ToolCallId ?? string.Empty,
                        ["content"] = message.Content,
                    });
                    break;
            }
        }
        return turns;
    }

    private static void AppendBlock(List<ConversationTurn> turns, string role, JsonObject block)
    {
        if (turns.Count > 0 && turns[^1].Role == role)
        {
            turns[^1].Blocks.Add(block);
            return;
        }
        var blocks = new JsonArray(block);
        turns.Add(new ConversationTurn(role, blocks));
    }

    private static Usage? ParseUsage(JsonNode? node)
    {
        if (node is not JsonObject usage) return null;
        return new Usage(
            usage["input_tokens"]?.GetValue<int?>() ?? 0,
            usage["output_tokens"]?.GetValue<int?>() ?? 0);
    }

    internal static string? MapStopReason(string? reason) => reason switch
    {
        "tool_use" => "tool_calls",
        "end_turn" => "stop",
        "stop_sequence" => "stop_sequence",
        "max_tokens" => "max_tokens",
        null => null,
        _ => reason,
    };

    private async Task<HttpResponseMessage> PostAsync(string path, JsonObject body, CancellationToken ct)
    {
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        httpRequest.Headers.Add("x-api-key", _apiKey);
        httpRequest.Headers.Add("anthropic-version", _apiVersion);
        return await _http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private static string Excerpt(string text) => text.Length <= 400 ? text : text[..400] + "…";

    /// <summary>One Anthropic conversation turn (role + content blocks). Internal for tests.</summary>
    internal sealed class ConversationTurn
    {
        /// <summary>Creates a turn.</summary>
        public ConversationTurn(string role, JsonArray blocks)
        {
            Role = role;
            Blocks = blocks;
        }

        /// <summary>"user" or "assistant".</summary>
        public string Role { get; }

        /// <summary>The content blocks.</summary>
        public JsonArray Blocks { get; }
    }
}

/// <summary>Minimal SSE reader shared by the Anthropic provider. Internal.</summary>
internal static class Sse
{
    /// <summary>Yields every <c>data:</c> payload line from the stream.</summary>
    public static async IAsyncEnumerable<string> ReadDataAsync(
        Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null) yield break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            yield return line.Length > 5 ? line[5..].TrimStart() : string.Empty;
        }
    }
}
