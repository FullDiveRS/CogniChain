using System.Text.Json;

namespace CogniChain.Core;

/// <summary>
/// Parses JSON out of a model reply and deserializes it to <typeparamref name="T"/>.
/// Tolerates markdown fences and prose around the JSON.
/// </summary>
public sealed class JsonOutputParser<T> : IOutputParser<T>
{
    /// <inheritdoc />
    public Task<T> InvokeAsync(ChatResult input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var raw = input.Text;
        var json = JsonExtractor.Extract(raw)
            ?? throw new OutputParserException("No JSON object or array found in the model output.", raw);
        try
        {
            var value = JsonSerializer.Deserialize<T>(json, CogniChainJson.ReaderOptions);
            if (value is null) throw new OutputParserException("The JSON in the model output deserialized to null.", raw);
            return Task.FromResult(value);
        }
        catch (JsonException ex)
        {
            throw new OutputParserException($"Failed to deserialize model output as {typeof(T).Name}: {ex.Message}", raw, ex);
        }
    }
}
