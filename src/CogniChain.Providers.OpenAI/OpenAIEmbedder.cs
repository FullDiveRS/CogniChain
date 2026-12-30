using System.Text;
using System.Text.Json.Nodes;
using CogniChain.Core;

namespace CogniChain.Providers.OpenAI;

/// <summary>
/// Embeddings backed by the OpenAI embeddings API
/// (text-embedding-3-small / text-embedding-3-large / text-embedding-ada-002).
/// </summary>
public sealed class OpenAIEmbedder : IEmbedder
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly int _dimensions;
    private readonly int? _requestedDimensions;

    /// <summary>Creates an OpenAI embedder.</summary>
    /// <param name="apiKey">The OpenAI API key.</param>
    /// <param name="model">Embedding model id.</param>
    /// <param name="dimensions">Optional output dimensionality (supported by text-embedding-3*).</param>
    /// <param name="baseUrl">Override for OpenAI-compatible servers.</param>
    /// <param name="httpHandler">Optional handler (tests inject a fake transport).</param>
    public OpenAIEmbedder(
        string apiKey,
        string model = "text-embedding-3-small",
        int? dimensions = null,
        string? baseUrl = null,
        HttpMessageHandler? httpHandler = null)
    {
        _apiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _baseUrl = (baseUrl ?? "https://api.openai.com/v1/").TrimEnd('/') + "/";
        _requestedDimensions = dimensions;
        _dimensions = dimensions ?? InferDimensions(model);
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
            ["model"] = _model,
            ["input"] = new JsonArray(texts.Select(t => JsonValue.Create(t)!).ToArray()),
        };
        if (_requestedDimensions is { } d) body["dimensions"] = d;

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "embeddings")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        httpRequest.Headers.Add("Authorization", $"Bearer {_apiKey}");
        using var response = await _http.SendAsync(httpRequest, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new CogniChainException($"OpenAI embeddings request failed ({(int)response.StatusCode}): {text[..Math.Min(text.Length, 400)]}");

        var root = JsonNode.Parse(text)?.AsObject()
            ?? throw new CogniChainException("OpenAI embeddings returned an empty response body.");
        var data = root["data"]?.AsArray() ?? throw new CogniChainException("OpenAI embeddings response contained no data.");

        var vectors = new List<float[]>(data.Count());
        foreach (var item in data)
        {
            if (item is not JsonObject entry) continue;
            var index = entry["index"]?.GetValue<int?>() ?? vectors.Count;
            var array = entry["embedding"]?.AsArray()
                ?? throw new CogniChainException("OpenAI embeddings entry contained no vector.");
            var vector = new float[array.Count()];
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] = (float)array[i]!.GetValue<double>();
            }
            vectors.Add(vector);
        }
        return vectors;
    }

    private static int InferDimensions(string model) => model switch
    {
        var m when m.Contains("3-large") => 3072,
        _ => 1536,
    };
}
