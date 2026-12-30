namespace CogniChain.Core;

/// <summary>
/// A typed two-step composition created by the <see cref="RunnableExtensions"/> Pipe methods.
/// Runs the first runnable, feeds its output into the second, and traces both steps.
/// </summary>
public sealed class RunnableSequence<TIn, TMid, TOut> : IRunnable<TIn, TOut>
{
    private readonly IRunnable<TIn, TMid> _first;
    private readonly IRunnable<TMid, TOut> _second;

    /// <summary>Creates a sequence of two runnables.</summary>
    public RunnableSequence(IRunnable<TIn, TMid> first, IRunnable<TMid, TOut> second, string? name = null)
    {
        _first = first ?? throw new ArgumentNullException(nameof(first));
        _second = second ?? throw new ArgumentNullException(nameof(second));
        Name = name ?? "sequence";
    }

    /// <summary>The name recorded in traces.</summary>
    public string Name { get; }

    /// <inheritdoc />
    public async Task<TOut> InvokeAsync(TIn input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var tracer = config?.Tracer;
        var runId = Guid.NewGuid().ToString("N")[..8];
        tracer?.Record(TraceEvent.Now(TraceEventKind.RunStart, Name, runId, detail: $"input: {typeof(TIn).Name}"));

        try
        {
            var mid = await _first.InvokeAsync(input, config, cancellationToken);
            var output = await _second.InvokeAsync(mid, config, cancellationToken);
            tracer?.Record(TraceEvent.Now(TraceEventKind.RunEnd, Name, runId, detail: "ok"));
            return output;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            tracer?.Record(TraceEvent.Now(TraceEventKind.Error, Name, runId, detail: ex.Message));
            throw;
        }
    }
}

/// <summary>Composition operators for runnables (the LCEL equivalent).</summary>
public static class RunnableExtensions
{
    /// <summary>
    /// Chains this runnable into <paramref name="second"/> — the equivalent of
    /// LangChain's <c>|</c> operator: <c>prompt | model | parser</c> becomes
    /// <c>prompt.Pipe(model).Pipe(parser)</c>.
    /// </summary>
    public static RunnableSequence<TIn, TMid, TOut> Pipe<TIn, TMid, TOut>(
        this IRunnable<TIn, TMid> first, IRunnable<TMid, TOut> second, string? name = null)
        => new(first, second, name);

    /// <summary>Appends a synchronous lambda to the chain.</summary>
    public static RunnableSequence<TIn, TMid, TNext> Pipe<TIn, TMid, TNext>(
        this IRunnable<TIn, TMid> first, Func<TMid, TNext> next, string? name = null)
        => new(first, new RunnableLambda<TMid, TNext>(next, null, name), name);

    /// <summary>Wraps the runnable with automatic retry on failure.</summary>
    public static RetryRunnable<TIn, TOut> WithRetry<TIn, TOut>(
        this IRunnable<TIn, TOut> inner, int maxAttempts = 3, TimeSpan? delay = null)
        => new(inner, maxAttempts, delay);

    /// <summary>Runs the runnable synchronously (convenience extension for class-typed runnables).</summary>
    public static TOut Invoke<TIn, TOut>(this IRunnable<TIn, TOut> runnable, TIn input, RunnableConfig? config = null)
        => runnable.InvokeAsync(input, config, config?.CancellationToken ?? CancellationToken.None)
            .GetAwaiter().GetResult();

    /// <summary>Runs the runnable for every input, in order (convenience extension).</summary>
    public static IReadOnlyList<TOut> Batch<TIn, TOut>(
        this IRunnable<TIn, TOut> runnable, IEnumerable<TIn> inputs, RunnableConfig? config = null)
    {
        var ct = config?.CancellationToken ?? CancellationToken.None;
        var results = new List<TOut>();
        foreach (var input in inputs)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(runnable.Invoke(input, config));
        }
        return results;
    }

    /// <summary>Gives the runnable a name used in traces.</summary>
    public static NamedRunnable<TIn, TOut> WithName<TIn, TOut>(this IRunnable<TIn, TOut> inner, string name)
        => new(inner, name);
}

/// <summary>Renames a runnable for tracing purposes.</summary>
public sealed class NamedRunnable<TIn, TOut> : IRunnable<TIn, TOut>
{
    private readonly IRunnable<TIn, TOut> _inner;

    /// <summary>Creates a named wrapper.</summary>
    public NamedRunnable(IRunnable<TIn, TOut> inner, string name)
    {
        _inner = inner;
        Name = name;
    }

    /// <summary>The name recorded in traces.</summary>
    public string Name { get; }

    /// <inheritdoc />
    public Task<TOut> InvokeAsync(TIn input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
        => _inner.InvokeAsync(input, config?.WithRunName(Name), cancellationToken);

    /// <inheritdoc />
    public IAsyncEnumerable<TOut> StreamAsync(TIn input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
        => _inner.StreamAsync(input, config?.WithRunName(Name), cancellationToken);
}
