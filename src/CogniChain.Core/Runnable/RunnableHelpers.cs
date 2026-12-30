namespace CogniChain.Core;

/// <summary>A runnable that returns its input unchanged (useful with Router / Parallel).</summary>
public sealed class RunnablePassthrough<T> : IRunnable<T, T>
{
    /// <inheritdoc />
    public Task<T> InvokeAsync(T input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
        => Task.FromResult(input);
}

/// <summary>
/// Runs several branches over the same input and collects their outputs into
/// a dictionary (branches run sequentially, in insertion order).
/// </summary>
public sealed class RunnableParallel<TIn> : IRunnable<TIn, IReadOnlyDictionary<string, object?>>
{
    private readonly IReadOnlyDictionary<string, IRunnable<TIn, object?>> _branches;

    /// <summary>Creates a parallel runnable from named branches.</summary>
    public RunnableParallel(IReadOnlyDictionary<string, IRunnable<TIn, object?>> branches)
        => _branches = branches ?? throw new ArgumentNullException(nameof(branches));

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, object?>> InvokeAsync(
        TIn input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var results = new Dictionary<string, object?>(_branches.Count);
        foreach (var (key, branch) in _branches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results[key] = await branch.InvokeAsync(input, config, cancellationToken);
        }
        return results;
    }
}

/// <summary>Picks a runnable at runtime based on the input (a router / branch).</summary>
public sealed class RunnableRouter<TIn, TOut> : IRunnable<TIn, TOut>
{
    private readonly Func<TIn, IRunnable<TIn, TOut>> _route;

    /// <summary>Creates a router with the given selector function.</summary>
    public RunnableRouter(Func<TIn, IRunnable<TIn, TOut>> route, string? name = null)
    {
        _route = route ?? throw new ArgumentNullException(nameof(route));
        Name = name ?? "router";
    }

    /// <summary>The name recorded in traces.</summary>
    public string Name { get; }

    /// <inheritdoc />
    public Task<TOut> InvokeAsync(TIn input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
        => _route(input).InvokeAsync(input, config, cancellationToken);
}

/// <summary>Retries a failing runnable a bounded number of times with a fixed delay.</summary>
public sealed class RetryRunnable<TIn, TOut> : IRunnable<TIn, TOut>
{
    private readonly IRunnable<TIn, TOut> _inner;
    private readonly TimeSpan _delay;

    /// <summary>Creates a retry wrapper.</summary>
    public RetryRunnable(IRunnable<TIn, TOut> inner, int maxAttempts = 3, TimeSpan? delay = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        MaxAttempts = Math.Max(1, maxAttempts);
        _delay = delay ?? TimeSpan.FromMilliseconds(200);
    }

    /// <summary>The maximum number of attempts (including the first).</summary>
    public int MaxAttempts { get; }

    /// <inheritdoc />
    public async Task<TOut> InvokeAsync(TIn input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await _inner.InvokeAsync(input, config, cancellationToken);
            }
            catch (Exception ex) when (attempt < MaxAttempts && ex is not OperationCanceledException)
            {
                await Task.Delay(_delay, cancellationToken);
            }
        }
    }
}

/// <summary>Factory helpers for common runnables.</summary>
public static class Runnable
{
    /// <summary>Wraps a synchronous lambda.</summary>
    public static RunnableLambda<TIn, TOut> Lambda<TIn, TOut>(Func<TIn, TOut> func, string? name = null)
        => new(func, name: name);

    /// <summary>Wraps an asynchronous lambda.</summary>
    public static RunnableLambda<TIn, TOut> Lambda<TIn, TOut>(Func<TIn, CancellationToken, Task<TOut>> func, string? name = null)
        => new(func, name);

    /// <summary>A passthrough runnable.</summary>
    public static RunnablePassthrough<T> Passthrough<T>() => new();

    /// <summary>Runs named branches over the same input.</summary>
    public static RunnableParallel<TIn> Parallel<TIn>(params (string Key, IRunnable<TIn, object?> Runnable)[] branches)
    {
        var dict = new Dictionary<string, IRunnable<TIn, object?>>(branches.Length);
        foreach (var (key, runnable) in branches) dict[key] = runnable;
        return new RunnableParallel<TIn>(dict);
    }

    /// <summary>A runtime router.</summary>
    public static RunnableRouter<TIn, TOut> Router<TIn, TOut>(Func<TIn, IRunnable<TIn, TOut>> route, string? name = null)
        => new(route, name);
}
