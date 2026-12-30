namespace CogniChain.Core;

/// <summary>
/// Wraps an arbitrary lambda as a runnable — the workhorse for gluing
/// non-LLM steps (parsing, formatting, I/O) into a chain.
/// </summary>
public sealed class RunnableLambda<TIn, TOut> : IRunnable<TIn, TOut>
{
    private readonly Func<TIn, TOut>? _sync;
    private readonly Func<TIn, CancellationToken, Task<TOut>>? _async;

    /// <summary>Creates a lambda runnable from a synchronous function (and optional async form).</summary>
    public RunnableLambda(Func<TIn, TOut> sync, Func<TIn, CancellationToken, Task<TOut>>? async = null, string? name = null)
    {
        _sync = sync ?? throw new ArgumentNullException(nameof(sync));
        _async = async;
        Name = name ?? $"lambda<{typeof(TIn).Name} -> {typeof(TOut).Name}>";
    }

    /// <summary>Creates a lambda runnable from an async function.</summary>
    public RunnableLambda(Func<TIn, CancellationToken, Task<TOut>> async, string? name = null)
        : this(input => async(input, CancellationToken.None).GetAwaiter().GetResult(), async, name)
    {
    }

    /// <summary>A short name used in traces.</summary>
    public string Name { get; }

    /// <inheritdoc />
    public async Task<TOut> InvokeAsync(TIn input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_async is not null) return await _async(input, cancellationToken);
        return _sync!(input);
    }
}
