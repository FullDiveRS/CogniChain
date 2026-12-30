using CogniChain.Core;
using CogniChain.Memory;

namespace CogniChain.Agents;

/// <summary>
/// Drives an <see cref="IAgent"/> in a loop: plan → execute tools → observe →
/// repeat, until the agent finishes or the iteration budget is spent.
/// Handles tracing, memory and tool errors (an error becomes an observation,
/// so the agent can recover).
/// </summary>
public sealed class AgentExecutor : IRunnable<string, AgentResult>
{
    private readonly IAgent _agent;
    private readonly IChatMemory? _memory;
    private readonly ToolRegistry _registry = new();

    /// <summary>Creates an executor.</summary>
    /// <param name="agent">The agent to drive.</param>
    /// <param name="tools">Tools available to the executor (the agent usually sees the same list).</param>
    /// <param name="memory">Optional chat memory for multi-turn conversations.</param>
    /// <param name="maxIterations">Safety bound on plan→act rounds.</param>
    /// <param name="name">Name used in traces / multi-agent routing.</param>
    public AgentExecutor(
        IAgent agent,
        IEnumerable<ITool>? tools = null,
        IChatMemory? memory = null,
        int maxIterations = 10,
        string? name = null)
    {
        _agent = agent ?? throw new ArgumentNullException(nameof(agent));
        _memory = memory;
        MaxIterations = Math.Max(1, maxIterations);
        Name = name ?? agent.Name;
        if (tools is not null) _registry.RegisterAll(tools);
    }

    /// <summary>The executor's name.</summary>
    public string Name { get; }

    /// <summary>The iteration budget.</summary>
    public int MaxIterations { get; }

    /// <summary>The tool registry the executor dispatches to.</summary>
    public ToolRegistry Tools => _registry;

    /// <summary>The driven agent.</summary>
    public IAgent Agent => _agent;

    /// <inheritdoc />
    public async Task<AgentResult> InvokeAsync(
        string input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var tracer = config?.Tracer;
        var runId = Guid.NewGuid().ToString("N")[..8];
        var steps = new List<AgentStep>();
        var history = _memory?.Load() ?? Array.Empty<ChatMessage>();

        tracer?.Record(TraceEvent.Now(TraceEventKind.AgentStep, Name, runId, detail: $"start: {input}"));

        for (var iteration = 1; iteration <= MaxIterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = new AgentState { Input = input, Steps = steps, History = history };
            var decision = await _agent.PlanAsync(state, cancellationToken);

            switch (decision)
            {
                case AgentFinish finish:
                    steps.Add(new AgentStep(decision, Array.Empty<ToolOutput>()));
                    tracer?.Record(TraceEvent.Now(TraceEventKind.AgentStep, Name, runId, detail: $"finish: {finish.Output}"));
                    _memory?.Append(ChatMessage.User(input));
                    _memory?.Append(ChatMessage.Assistant(finish.Output));
                    return new AgentResult(finish.Output, steps, HitMaxIterations: false);

                case AgentAction action:
                {
                    var observations = new List<ToolOutput>(action.Calls.Count);
                    foreach (var call in action.Calls)
                    {
                        var output = await ExecuteTool(call, input, config, cancellationToken);
                        observations.Add(output);
                        tracer?.Record(TraceEvent.Now(
                            TraceEventKind.ToolEnd, call.Name, runId,
                            detail: $"{(output.IsError ? "ERROR" : "ok")}: {output.Content}"));
                    }
                    steps.Add(new AgentStep(decision, observations));
                    tracer?.Record(TraceEvent.Now(
                        TraceEventKind.AgentStep, Name, runId,
                        detail: $"iteration {iteration}: action {string.Join(", ", action.Calls.Select(c => c.Name))}"));
                    break;
                }

                default:
                    throw new CogniChainException($"Unknown agent decision type: {decision.GetType().Name}");
            }
        }

        tracer?.Record(TraceEvent.Now(TraceEventKind.AgentStep, Name, runId, detail: "max iterations reached"));
        return new AgentResult(
            "The agent stopped after reaching its iteration limit without producing a final answer.",
            steps,
            HitMaxIterations: true);
    }

    private async Task<ToolOutput> ExecuteTool(
        ToolCall call, string rawInput, RunnableConfig? config, CancellationToken ct)
    {
        var tracer = config?.Tracer;
        tracer?.Record(TraceEvent.Now(TraceEventKind.ToolStart, call.Name, runId: Guid.NewGuid().ToString("N")[..8], detail: call.ArgumentsJson));

        var tool = _registry.Get(call.Name);
        if (tool is null)
        {
            return ToolOutput.Fail(
                $"Unknown tool '{call.Name}'. Available tools: {string.Join(", ", _registry.Names)}.");
        }

        var normalized = ToolCallingAgent.NormalizeCall(call);
        return await tool.RunAsync(normalized.ArgumentsJson, new ToolContext(rawInput, ct));
    }
}
