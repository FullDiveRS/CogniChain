using System.Text;
using System.Text.Json.Nodes;
using CogniChain.Core;

namespace CogniChain.Providers.OpenAI;

/// <summary>
/// Chat model backed by the OpenAI Chat Completions API (also used by most
/// OpenAI-compatible servers). Supports native tool calling and SSE streaming.
/// </summary>
public sealed class OpenAIChatModel : ChatModelBase
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _apiKey;
    private readonly string _model;

    /// <summary>Creates an OpenAI chat model.</summary>
    /// <param name="apiKey">The OpenAI API key (sk-...).</param>
    /// <param name="model">Model id, e.g. "gpt-4o-mini".</param>
    /// <param name="baseUrl">Override for OpenAI-compatible servers (e.g. Ollama, vLLM, LM Studio).</param>
    /// <param name="httpHandler">Optional handler (tests inject a fake transport).</param>
    public OpenAIChatModel(string apiKey, string model = "gpt-4o-mini", string? baseUrl = null, HttpMessageHandler? httpHandler = null)
    {
        _apiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _baseUrl = (baseUrl ?? "https://api.openai.com/v1/").TrimEnd('/') + "/";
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
        using var response = await PostAsync("chat/completions", body, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new CogniChainException($"OpenAI request failed ({(int)response.StatusCode}): {Excerpt(text)}");

        var root = JsonNode.Parse(text)?.AsObject()
            ?? throw new CogniChainException("OpenAI returned an empty response body.");

        var choice = root["choices"]?.AsArray().FirstOrDefault()?.AsObject()
            ?? throw new CogniChainException("OpenAI response contained no choices.");
        var message = choice["message"]!.AsObject();

        var content = (string?)message["content"] ?? string.Empty;
        var toolCalls = ParseToolCalls(message["tool_calls"]);
        var chatMessage = toolCalls is { Count: > 0 }
            ? ChatMessage.AssistantWithToolCalls(toolCalls, content)
            : ChatMessage.Assistant(content);

        var usage = ParseUsage(root["usage"]);
        var finishReason = MapFinishReason((string?)choice["finish_reason"]);
        return new ChatResult(chatMessage, usage, finishReason);
    }

    /// <inheritdoc />
    public override async IAsyncEnumerable<ChatUpdate> Stream(
        ChatRequest request,
        RunnableConfig? config = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var body = BuildRequestBody(request, stream: true);
        using var response = await PostAsync("chat/completions", body, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new CogniChainException($"OpenAI streaming request failed ({(int)response.StatusCode}): {Excerpt(error)}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var contentBuilder = new StringBuilder();
        var toolAccumulator = new SortedDictionary<int, ToolCallBuilder>();

        string? finishReason = null;
        Usage? usage = null;

        await foreach (var payload in Sse.ReadDataAsync(stream, cancellationToken))
        {
            if (payload == "[DONE]") break;
            var chunk = JsonNode.Parse(payload)?.AsObject();
            if (chunk is null) continue;

            if (chunk["usage"] is { } usageNode) usage = ParseUsage(usageNode);
            var choice = chunk["choices"]?.AsArray().FirstOrDefault()?.AsObject();
            if (choice is null) continue;

            finishReason ??= MapFinishReason((string?)choice["finish_reason"]);
            var delta = choice["delta"]?.AsObject();
            if (delta is null) continue;

            var textDelta = (string?)delta["content"];
            if (!string.IsNullOrEmpty(textDelta))
            {
                contentBuilder.Append(textDelta);
                yield return ChatUpdate.Delta(textDelta);
            }

            if (delta["tool_calls"] is { } toolDeltaArray)
            {
                foreach (var node in toolDeltaArray.AsArray())
                {
                    if (node is not JsonObject toolDelta) continue;
                    var index = toolDelta["index"]?.GetValue<int>() ?? 0;
                    var builder = toolAccumulator.TryGetValue(index, out var existing)
                        ? existing
                        : toolAccumulator[index] = new ToolCallBuilder();
                    builder.Apply(toolDelta);
                }
            }
        }

        var toolCalls = toolAccumulator.Count == 0
            ? null
            : toolAccumulator.Values.Select(b => b.Build()).ToList();
        var finalMessage = toolCalls is { Count: > 0 }
            ? ChatMessage.AssistantWithToolCalls(toolCalls, contentBuilder.ToString())
            : ChatMessage.Assistant(contentBuilder.ToString());
        yield return ChatUpdate.FinalResult(new ChatResult(finalMessage, usage, finishReason ?? "stop"));
    }

    private JsonObject BuildRequestBody(ChatRequest request, bool stream)
    {
        var body = new JsonObject
        {
            ["model"] = request.Options.Model ?? _model,
            ["messages"] = BuildMessages(request),
            ["stream"] = stream,
        };

        if (request.Options.Temperature is { } t) body["temperature"] = t;
        if (request.Options.MaxOutputTokens is { } m) body["max_tokens"] = m;
        if (request.Options.TopP is { } p) body["top_p"] = p;
        if (request.Options.StopSequences is { } stop && stop.Count > 0)
            body["stop"] = new JsonArray(stop.Select(s => JsonValue.Create(s)!).ToArray());

        if (request.Options.Tools is { } tools && tools.Count > 0)
        {
            var toolArray = new JsonArray();
            foreach (var tool in tools)
            {
                toolArray.Add(new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["parameters"] = JsonNode.Parse(tool.ParametersJson)
                            ?? throw new CogniChainException($"Tool '{tool.Name}' has invalid parameters JSON."),
                    },
                });
            }
            body["tools"] = toolArray;
            if (request.Options.ToolChoice is { } choice)
            {
                body["tool_choice"] = choice is "auto" or "none" or "required"
                    ? JsonValue.Create(choice)
                    : new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = choice } };
            }
        }

        return body;
    }

    private static JsonArray BuildMessages(ChatRequest request)
    {
        var messages = new JsonArray();
        foreach (var message in request.Messages)
        {
            var obj = new JsonObject
            {
                ["role"] = message.Role switch
                {
                    ChatRole.System => "system",
                    ChatRole.User => "user",
                    ChatRole.Assistant => "assistant",
                    ChatRole.Tool => "tool",
                    _ => "user",
                },
                ["content"] = message.Content,
            };

            if (message.Role == ChatRole.Tool && message.ToolCallId is { } id)
                obj["tool_call_id"] = id;

            if (message.Role == ChatRole.Assistant && message.ToolCalls is { } calls && calls.Count > 0)
            {
                var callArray = new JsonArray();
                foreach (var call in calls)
                {
                    callArray.Add(new JsonObject
                    {
                        ["id"] = call.Id,
                        ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = call.ArgumentsJson },
                    });
                }
                obj["tool_calls"] = callArray;
            }

            messages.Add(obj);
        }
        return messages;
    }

    private async Task<HttpResponseMessage> PostAsync(string path, JsonObject body, CancellationToken ct)
    {
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        httpRequest.Headers.Add("Authorization", $"Bearer {_apiKey}");
        return await _http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    internal static IReadOnlyList<ToolCall>? ParseToolCalls(JsonNode? node)
    {
        if (node is not JsonArray array || array.Count == 0) return null;
        var calls = new List<ToolCall>(array.Count);
        foreach (var item in array)
        {
            if (item is not JsonObject call) continue;
            var function = call["function"]?.AsObject();
            if (function is null) continue;
            calls.Add(new ToolCall(
                (string?)call["id"] ?? Guid.NewGuid().ToString("N"),
                (string?)function["name"] ?? string.Empty,
                (string?)function["arguments"] ?? "{}"));
        }
        return calls;
    }

    internal static Usage? ParseUsage(JsonNode? node)
    {
        if (node is not JsonObject usage) return null;
        var input = usage["prompt_tokens"]?.GetValue<int?>() ?? 0;
        var output = usage["completion_tokens"]?.GetValue<int?>() ?? 0;
        return new Usage(input, output);
    }

    internal static string? MapFinishReason(string? reason) => reason switch
    {
        "tool_calls" or "function_call" => "tool_calls",
        "length" => "max_tokens",
        null => null,
        _ => reason,
    };

    private static string Excerpt(string text) => text.Length <= 400 ? text : text[..400] + "…";

    private sealed class ToolCallBuilder
    {
        private string? _id;
        private string? _name;
        private readonly StringBuilder _arguments = new();

        public void Apply(JsonObject delta)
        {
            _id ??= (string?)delta["id"];
            var function = delta["function"]?.AsObject();
            if (function is null) return;
            _name ??= (string?)function["name"];
            if ((string?)function["arguments"] is { } args) _arguments.Append(args);
        }

        public ToolCall Build() => new(_id ?? Guid.NewGuid().ToString("N"), _name ?? string.Empty, _arguments.ToString());
    }
}
