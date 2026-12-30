namespace CogniChain.Core;

/// <summary>The lifecycle events a tracer can receive.</summary>
public enum TraceEventKind
{
    /// <summary>A runnable pipeline started.</summary>
    RunStart,

    /// <summary>A runnable pipeline finished.</summary>
    RunEnd,

    /// <summary>A chat-model call started.</summary>
    LlmStart,

    /// <summary>A chat-model call finished.</summary>
    LlmEnd,

    /// <summary>A tool execution started.</summary>
    ToolStart,

    /// <summary>A tool execution finished.</summary>
    ToolEnd,

    /// <summary>An agent produced a decision or finished a step.</summary>
    AgentStep,

    /// <summary>Something failed.</summary>
    Error
}

/// <summary>One trace record describing a moment in a run.</summary>
public sealed record TraceEvent(
    TraceEventKind Kind,
    string Name,
    string RunId,
    string? ParentRunId,
    DateTimeOffset Timestamp,
    TimeSpan? Duration,
    string? Detail,
    IReadOnlyDictionary<string, object?> Data)
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyData = new Dictionary<string, object?>();

    /// <summary>Creates an event stamped with the current time.</summary>
    public static TraceEvent Now(
        TraceEventKind kind,
        string name,
        string runId,
        string? parentRunId = null,
        string? detail = null,
        TimeSpan? duration = null,
        IReadOnlyDictionary<string, object?>? data = null)
        => new(kind, name, runId, parentRunId, DateTimeOffset.UtcNow, duration, detail, data ?? EmptyData);
}

/// <summary>Receives <see cref="TraceEvent"/>s from running pipelines.</summary>
public interface ITracer
{
    /// <summary>Records one event. Implementations should not throw.</summary>
    void Record(TraceEvent traceEvent);
}
