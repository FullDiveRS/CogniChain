using System.Text.Json;

namespace CogniChain.Core;

/// <summary>Forwards events to several tracers.</summary>
public sealed class CompositeTracer : ITracer
{
    private readonly ITracer[] _tracers;

    /// <summary>Creates a composite tracer.</summary>
    public CompositeTracer(params ITracer[] tracers) => _tracers = tracers;

    /// <inheritdoc />
    public void Record(TraceEvent traceEvent)
    {
        foreach (var tracer in _tracers) tracer.Record(traceEvent);
    }
}

/// <summary>Writes events to the console, one line per event, with kind prefixes.</summary>
public sealed class ConsoleTracer : ITracer
{
    /// <inheritdoc />
    public void Record(TraceEvent traceEvent)
    {
        var duration = traceEvent.Duration is { } d ? $" [{(int)d.TotalMilliseconds} ms]" : string.Empty;
        var detail = string.IsNullOrEmpty(traceEvent.Detail) ? string.Empty : $" — {Truncate(traceEvent.Detail)}";
        Console.WriteLine($"[{traceEvent.Timestamp:HH:mm:ss.fff}] {traceEvent.Kind,-9} {traceEvent.Name}{duration}{detail}");
    }

    private static string Truncate(string? text) =>
        string.IsNullOrEmpty(text) || text.Length <= 200 ? text ?? string.Empty : text[..200] + "…";
}

/// <summary>Collects events in memory for inspection (tests, debugging, dashboards).</summary>
public sealed class InMemoryTracer : ITracer
{
    private readonly object _gate = new();
    private readonly List<TraceEvent> _events = new();

    /// <inheritdoc />
    public void Record(TraceEvent traceEvent)
    {
        lock (_gate) _events.Add(traceEvent);
    }

    /// <summary>A snapshot of all recorded events, in order.</summary>
    public IReadOnlyList<TraceEvent> Events
    {
        get { lock (_gate) return _events.ToArray(); }
    }

    /// <summary>Number of recorded events.</summary>
    public int Count
    {
        get { lock (_gate) return _events.Count; }
    }

    /// <summary>All events of one kind, in order.</summary>
    public IReadOnlyList<TraceEvent> OfKind(TraceEventKind kind) => Events.Where(e => e.Kind == kind).ToArray();

    /// <summary>Serializes the event list to JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(
        Events.Select(e => new
        {
            kind = e.Kind.ToString(),
            name = e.Name,
            runId = e.RunId,
            parent = e.ParentRunId,
            at = e.Timestamp,
            durationMs = e.Duration?.TotalMilliseconds,
            detail = e.Detail,
        }),
        CogniChainJson.WriterOptions);
}

/// <summary>Appends each event as one JSON line to a file (JSONL — easy to post-process).</summary>
public sealed class JsonlTracer : ITracer
{
    private readonly object _gate = new();

    /// <summary>Creates a tracer writing to <paramref name="filePath"/> (created lazily, appended).</summary>
    public JsonlTracer(string filePath) => FilePath = filePath;

    /// <summary>The JSONL file path.</summary>
    public string FilePath { get; }

    /// <inheritdoc />
    public void Record(TraceEvent traceEvent)
    {
        lock (_gate)
        {
            File.AppendAllText(FilePath, JsonSerializer.Serialize(new
            {
                kind = traceEvent.Kind.ToString(),
                name = traceEvent.Name,
                runId = traceEvent.RunId,
                parent = traceEvent.ParentRunId,
                at = traceEvent.Timestamp,
                durationMs = traceEvent.Duration?.TotalMilliseconds,
                detail = traceEvent.Detail,
            }) + Environment.NewLine);
        }
    }
}
