using System.Text.Json.Nodes;

namespace CogniChain.Core;

/// <summary>
/// Structured-output parser: describes the expected shape as a JSON schema
/// (generated from <typeparamref name="T"/>), instructs the model to emit only
/// that JSON, and deserializes the reply into <typeparamref name="T"/>.
/// </summary>
public sealed class StructuredOutputParser<T> : IOutputParser<T>
{
    private readonly JsonOutputParser<T> _inner = new();

    /// <summary>Creates a parser; the schema is generated from <typeparamref name="T"/>.</summary>
    public StructuredOutputParser()
    {
        Schema = JsonSchemaGenerator.FromType<T>();
        SchemaJson = Schema.ToJsonString(CogniChainJson.WriterOptions);
    }

    /// <summary>The generated JSON schema (as a node).</summary>
    public JsonObject Schema { get; }

    /// <summary>The generated JSON schema (as text, indented).</summary>
    public string SchemaJson { get; }

    /// <summary>
    /// The instruction block to append to a prompt so the model knows exactly
    /// which JSON shape to emit.
    /// </summary>
    public string GetFormatInstructions()
        => "Return ONLY a single valid JSON object with no prose, no markdown fences and no trailing text, "
           + "matching this JSON schema (all described fields are required unless marked nullable):\n"
           + SchemaJson;

    /// <inheritdoc />
    public Task<T> InvokeAsync(ChatResult input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
        => _inner.InvokeAsync(input, config, cancellationToken);
}

/// <summary>Extensions that give models structured-output superpowers.</summary>
public static class StructuredModelExtensions
{
    /// <summary>
    /// Wraps a chat model into a <c>string → T</c> runnable that asks the model
    /// for JSON matching the schema of <typeparamref name="T"/> and parses it.
    /// </summary>
    public static IRunnable<string, T> WithStructuredOutput<T>(
        this IChatModel model, string? extraInstructions = null)
    {
        var parser = new StructuredOutputParser<T>();
        var system = "You are a precise information-extraction engine. "
                     + parser.GetFormatInstructions()
                     + (extraInstructions is null ? "" : "\n" + extraInstructions);
        return Runnable.Lambda<string, T>(
            async (question, ct) =>
            {
                var request = new ChatRequest(new[]
                {
                    ChatMessage.System(system),
                    ChatMessage.User(question),
                });
                var result = await model.InvokeAsync(request, null, ct);
                return await parser.InvokeAsync(result, null, ct);
            },
            name: $"structured-output<{typeof(T).Name}>");
    }
}
