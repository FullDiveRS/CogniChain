using System.Runtime.CompilerServices;

namespace CogniChain.Core;

/// <summary>
/// Runtime configuration flowing through a runnable pipeline: cancellation,
/// tracing and per-run metadata. Pass <see cref="Default"/> when you do not care.
/// </summary>
public sealed class RunnableConfig
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyMetadata =
        new Dictionary<string, object?>();

    /// <summary>Cancellation observed by every runnable in the chain.</summary>
    public CancellationToken CancellationToken { get; init; } = CancellationToken.None;

    /// <summary>Optional tracer receiving run / model / tool lifecycle events.</summary>
    public ITracer? Tracer { get; init; }

    /// <summary>Overrides the name recorded for this run.</summary>
    public string? RunName { get; init; }

    /// <summary>Metadata attached to trace events for this run.</summary>
    public IReadOnlyDictionary<string, object?> Metadata { get; init; } = EmptyMetadata;

    /// <summary>A shared default configuration.</summary>
    public static RunnableConfig Default { get; } = new();

    /// <summary>Returns a copy with a different run name.</summary>
    public RunnableConfig WithRunName(string name) => new()
    {
        CancellationToken = CancellationToken,
        Tracer = Tracer,
        RunName = name,
        Metadata = Metadata,
    };

    /// <summary>Returns a copy with the given tracer attached.</summary>
    public RunnableConfig WithTracer(ITracer tracer) => new()
    {
        CancellationToken = CancellationToken,
        Tracer = tracer,
        RunName = RunName,
        Metadata = Metadata,
    };

    /// <summary>Returns a copy with an additional metadata entry.</summary>
    public RunnableConfig WithMetadata(string key, object? value)
    {
        var meta = new Dictionary<string, object?>(Metadata) { [key] = value };
        return new()
        {
            CancellationToken = CancellationToken,
            Tracer = Tracer,
            RunName = RunName,
            Metadata = meta,
        };
    }
}

/// <summary>
/// The core CogniChain composition primitive (the equivalent of LangChain's
/// LCEL <c>Runnable</c>): a typed, traceable, streamable unit of work.
/// Implement at least <see cref="InvokeAsync"/>; the other members have
/// sensible default implementations.
/// </summary>
public interface IRunnable<in TIn, TOut>
{
    /// <summary>Runs the step asynchronously.</summary>
    Task<TOut> InvokeAsync(TIn input, RunnableConfig? config = null, CancellationToken cancellationToken = default);

    /// <summary>Runs the step synchronously.</summary>
    TOut Invoke(TIn input, RunnableConfig? config = null)
        => InvokeAsync(input, config, config?.CancellationToken ?? CancellationToken.None)
            .GetAwaiter().GetResult();

    /// <summary>
    /// Streams intermediate results. The default implementation yields the
    /// complete result as a single chunk; stream-capable runnables override this.
    /// </summary>
    async IAsyncEnumerable<TOut> StreamAsync(
        TIn input,
        RunnableConfig? config = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return await InvokeAsync(input, config, cancellationToken);
    }

    /// <summary>Runs the step for every input, in order.</summary>
    IReadOnlyList<TOut> Batch(IEnumerable<TIn> inputs, RunnableConfig? config = null)
    {
        var ct = config?.CancellationToken ?? CancellationToken.None;
        var results = new List<TOut>();
        foreach (var input in inputs)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(Invoke(input, config));
        }
        return results;
    }
}
