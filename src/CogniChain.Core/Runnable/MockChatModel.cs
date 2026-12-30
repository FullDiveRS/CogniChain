using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CogniChain.Core;

/// <summary>
/// A scripted chat model for tests and offline demos. Deterministic, requires
/// no network: supply a responder function or a script of replies.
/// </summary>
public sealed class MockChatModel : ChatModelBase
{
    private readonly Func<ChatRequest, ChatResult> _responder;

    private MockChatModel(Func<ChatRequest, ChatResult> responder, string name)
    {
        _responder = responder;
        _name = name;
    }

    private readonly string _name;

    /// <inheritdoc />
    public override string ModelName => _name;

    /// <summary>Creates a mock model from a fully-controlled responder.</summary>
    public static MockChatModel Create(Func<ChatRequest, ChatResult> responder, string? name = null)
        => new(responder, name ?? "mock");

    /// <summary>Creates a mock model whose replies are plain text.</summary>
    public static MockChatModel Create(Func<ChatRequest, string> textResponder, string? name = null)
        => Create(request => new ChatResult(ChatMessage.Assistant(textResponder(request))), name);

    /// <summary>A mock that echoes the last user message back.</summary>
    public static MockChatModel Echo(string? prefix = null)
        => Create(request =>
        {
            var last = request.LastMessageOf(ChatRole.User);
            return (prefix ?? "") + (last?.Content ?? string.Empty);
        }, "mock-echo");

    /// <summary>
    /// A mock that plays back a fixed script of replies, in order. Throws when
    /// the script is exhausted (so tests fail loudly instead of looping silently).
    /// </summary>
    public static MockChatModel Scripted(params string[] replies)
    {
        var queue = new Queue<string>(replies);
        return Create(_ => queue.Count > 0
            ? queue.Dequeue()
            : throw new InvalidOperationException(
                "MockChatModel script exhausted: the model received more calls than scripted replies."),
            "mock-scripted");
    }

    /// <summary>
    /// Like <see cref="Scripted"/>, but plays back complete results — used to
    /// script tool calls and other structured replies.
    /// </summary>
    public static MockChatModel ScriptedResults(params ChatResult[] results)
    {
        var queue = new Queue<ChatResult>(results);
        return Create(_ => queue.Count > 0
            ? queue.Dequeue()
            : throw new InvalidOperationException(
                "MockChatModel script exhausted: the model received more calls than scripted results."),
            "mock-scripted-results");
    }

    /// <summary>A mock that replies with a JSON serialization of <paramref name="payload"/>.</summary>
    public static MockChatModel Json<T>(T payload, string? preamble = null)
        => Create(_ => new ChatResult(ChatMessage.Assistant(
            (preamble ?? string.Empty) + JsonSerializer.Serialize(payload, CogniChainJson.WriterOptions))),
            "mock-json");

    /// <inheritdoc />
    protected override Task<ChatResult> GenerateCoreAsync(
        ChatRequest request, RunnableConfig? config, CancellationToken cancellationToken)
        => Task.FromResult(_responder(request));

    /// <inheritdoc />
    public override async IAsyncEnumerable<ChatUpdate> Stream(
        ChatRequest request,
        RunnableConfig? config = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(request, config, cancellationToken);
        foreach (var chunk in SplitWords(result.Text))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return ChatUpdate.Delta(chunk);
        }
        yield return ChatUpdate.FinalResult(result);
    }

    private static IEnumerable<string> SplitWords(string text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        var sb = new StringBuilder();
        foreach (var c in text)
        {
            sb.Append(c);
            if (c == ' ')
            {
                yield return sb.ToString();
                sb.Clear();
            }
        }
        if (sb.Length > 0) yield return sb.ToString();
    }
}
