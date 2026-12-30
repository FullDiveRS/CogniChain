using System.Runtime.CompilerServices;

namespace CogniChain.Core;

/// <summary>
/// A chat model: the LangChain-equivalent abstraction every provider
/// (OpenAI, Anthropic, Azure OpenAI, Mock, Cognify offline brain) implements.
/// </summary>
public interface IChatModel : IRunnable<ChatRequest, ChatResult>
{
    /// <summary>Human-readable model identifier (e.g. "gpt-4o-mini", "cognify:Aria").</summary>
    string ModelName { get; }

    /// <summary>
    /// Streams the response as incremental <see cref="ChatUpdate"/>s, ending with
    /// an event whose <see cref="ChatUpdate.Final"/> holds the complete result.
    /// </summary>
    IAsyncEnumerable<ChatUpdate> Stream(
        ChatRequest request,
        RunnableConfig? config = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Base class implementing request/response tracing for chat models.
/// Subclasses implement <see cref="GenerateCoreAsync"/> (and optionally override <see cref="Stream"/>).
/// </summary>
public abstract class ChatModelBase : IChatModel
{
    /// <inheritdoc />
    public abstract string ModelName { get; }

    /// <summary>The actual generation logic, implemented by the provider.</summary>
    protected abstract Task<ChatResult> GenerateCoreAsync(
        ChatRequest request, RunnableConfig? config, CancellationToken cancellationToken);

    /// <inheritdoc />
    public async Task<ChatResult> InvokeAsync(
        ChatRequest request, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var tracer = config?.Tracer;
        var runId = Guid.NewGuid().ToString("N")[..8];
        tracer?.Record(TraceEvent.Now(
            TraceEventKind.LlmStart, ModelName, runId,
            detail: Truncate(request.ToTranscript())));

        var started = DateTimeOffset.UtcNow;
        try
        {
            var result = await GenerateCoreAsync(request, config, cancellationToken);
            var duration = DateTimeOffset.UtcNow - started;
            tracer?.Record(TraceEvent.Now(
                TraceEventKind.LlmEnd, ModelName, runId,
                duration: duration,
                detail: Truncate($"finish={result.FinishReason ?? "stop"} tokens={result.Usage?.TotalTokens.ToString() ?? "?"} text={result.Text}")));
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            tracer?.Record(TraceEvent.Now(TraceEventKind.Error, ModelName, runId, detail: ex.Message));
            throw;
        }
    }

    /// <summary>
    /// Default streaming implementation: generates fully, then yields one final event.
    /// Providers with real token streams override this.
    /// </summary>
    public virtual async IAsyncEnumerable<ChatUpdate> Stream(
        ChatRequest request,
        RunnableConfig? config = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(request, config, cancellationToken);
        yield return ChatUpdate.FinalResult(result);
    }

    private static string Truncate(string text) => text.Length <= 300 ? text : text[..300] + "…";
}
