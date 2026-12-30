using System.Text;
using System.Text.Json.Nodes;
using CogniChain.Core;

namespace CogniChain.Providers.AzureOpenAI;

/// <summary>
/// Chat model backed by an Azure OpenAI deployment (Chat Completions wire format).
/// Configure with the resource endpoint, deployment name and API key.
/// </summary>
public sealed class AzureOpenAIChatModel : ChatModelBase
{
    private readonly HttpClient _http;
    private readonly string _endpoint;
    private readonly string _deployment;
    private readonly string _apiKey;
    private readonly string _apiVersion;
    private readonly string? _modelId;

    /// <summary>Creates an Azure OpenAI chat model.</summary>
    /// <param name="endpoint">Resource endpoint, e.g. "https://my-resource.openai.azure.com".</param>
    /// <param name="deployment">Deployment (or model) name.</param>
    /// <param name="apiKey">The Azure OpenAI API key.</param>
    /// <param name="apiVersion">Azure OpenAI API version.</param>
    /// <param name="modelId">Optional model id reported as <see cref="ModelName"/>.</param>
    /// <param name="httpHandler">Optional handler (tests inject a fake transport).</param>
    public AzureOpenAIChatModel(
        string endpoint,
        string deployment,
        string apiKey,
        string apiVersion = "2024-10-21",
        string? modelId = null,
        HttpMessageHandler? httpHandler = null)
    {
        _endpoint = (endpoint ?? throw new ArgumentNullException(nameof(endpoint))).TrimEnd('/') + "/";
        _deployment = deployment ?? throw new ArgumentNullException(nameof(deployment));
        _apiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey));
        _apiVersion = apiVersion ?? throw new ArgumentNullException(nameof(apiVersion));
        _modelId = modelId;
        _http = httpHandler is null ? new HttpClient() : new HttpClient(httpHandler, disposeHandler: true);
        _http.Timeout = TimeSpan.FromMinutes(2);
    }

    /// <inheritdoc />
    public override string ModelName => _modelId ?? $"azure:{_deployment}";

    /// <inheritdoc />
    protected override async Task<ChatResult> GenerateCoreAsync(
        ChatRequest request, RunnableConfig? config, CancellationToken cancellationToken)
    {
        var body = BuildRequestBody(request);
        using var response = await PostAsync(body, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new CogniChainException($"Azure OpenAI request failed ({(int)response.StatusCode}): {Excerpt(text)}");

        var root = JsonNode.Parse(text)?.AsObject()
            ?? throw new CogniChainException("Azure OpenAI returned an empty response body.");

        var choice = root["choices"]?.AsArray().FirstOrDefault()?.AsObject()
            ?? throw new CogniChainException("Azure OpenAI response contained no choices.");
        var message = choice["message"]!.AsObject();

        var content = (string?)message["content"] ?? string.Empty;
        var toolCalls = ParseToolCalls(message["tool_calls"]);
        var chatMessage = toolCalls is { Count: > 0 }
            ? ChatMessage.AssistantWithToolCalls(toolCalls, content)
            : ChatMessage.Assistant(content);

        var usage = ParseUsage(root["usage"]);
        return new ChatResult(chatMessage, usage, MapFinishReason((string?)choice["finish_reason"]));
    }

    private JsonObject BuildRequestBody(ChatRequest request)
    {
        var body = new JsonObject { ["messages"] = BuildMessages(request) };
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
            if (message.Role == ChatRole.Tool && message.ToolCallId is { } id) obj["tool_call_id"] = id;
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

    private async Task<HttpResponseMessage> PostAsync(JsonObject body, CancellationToken ct)
    {
        var url = $"{_endpoint}openai/deployments/{Uri.EscapeDataString(_deployment)}/chat/completions?api-version={_apiVersion}";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        httpRequest.Headers.Add("api-key", _apiKey);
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
        return new Usage(
            usage["prompt_tokens"]?.GetValue<int?>() ?? 0,
            usage["completion_tokens"]?.GetValue<int?>() ?? 0);
    }

    internal static string? MapFinishReason(string? reason) => reason switch
    {
        "tool_calls" or "function_call" => "tool_calls",
        "length" => "max_tokens",
        null => null,
        _ => reason,
    };

    private static string Excerpt(string text) => text.Length <= 400 ? text : text[..400] + "…";
}

/// <summary>
/// Embeddings backed by an Azure OpenAI deployment (ada-002 / text-embedding-3*).
/// </summary>
public sealed class AzureOpenAIEmbedder : IEmbedder
{
    private readonly HttpClient _http;
    private readonly string _endpoint;
    private readonly string _deployment;
    private readonly string _apiKey;
    private readonly string _apiVersion;
    private readonly int _dimensions;

    /// <summary>Creates an Azure OpenAI embedder.</summary>
    public AzureOpenAIEmbedder(
        string endpoint,
        string deployment,
        string apiKey,
        int dimensions = 1536,
        string apiVersion = "2024-10-21",
        HttpMessageHandler? httpHandler = null)
    {
        _endpoint = (endpoint ?? throw new ArgumentNullException(nameof(endpoint))).TrimEnd('/') + "/";
        _deployment = deployment ?? throw new ArgumentNullException(nameof(deployment));
        _apiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey));
        _apiVersion = apiVersion ?? throw new ArgumentNullException(nameof(apiVersion));
        _dimensions = dimensions;
        _http = httpHandler is null ? new HttpClient() : new HttpClient(httpHandler, disposeHandler: true);
        _http.Timeout = TimeSpan.FromMinutes(2);
    }

    /// <inheritdoc />
    public int Dimensions => _dimensions;

    /// <inheritdoc />
    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        var results = await EmbedBatchAsync(new[] { text }, cancellationToken);
        return results[0];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        var body = new JsonObject
        {
            ["input"] = new JsonArray(texts.Select(t => JsonValue.Create(t)!).ToArray()),
        };
        var url = $"{_endpoint}openai/deployments/{Uri.EscapeDataString(_deployment)}/embeddings?api-version={_apiVersion}";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        httpRequest.Headers.Add("api-key", _apiKey);
        using var response = await _http.SendAsync(httpRequest, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new CogniChainException($"Azure OpenAI embeddings request failed ({(int)response.StatusCode}): {text[..Math.Min(text.Length, 400)]}");

        var root = JsonNode.Parse(text)?.AsObject()
            ?? throw new CogniChainException("Azure OpenAI embeddings returned an empty response body.");
        var data = root["data"]?.AsArray() ?? throw new CogniChainException("Azure OpenAI embeddings response contained no data.");

        var vectors = new List<float[]>(data.Count());
        foreach (var item in data)
        {
            if (item is not JsonObject entry) continue;
            var index = entry["index"]?.GetValue<int?>() ?? vectors.Count;
            var array = entry["embedding"]?.AsArray()
                ?? throw new CogniChainException("Azure OpenAI embeddings entry contained no vector.");
            var vector = new float[array.Count()];
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] = (float)array[i]!.GetValue<double>();
            }
            vectors.Add(vector);
        }
        return vectors;
    }
}
