using CogniChain.Core;

namespace CogniChain.Agents;

/// <summary>What an agent decided to do next.</summary>
public abstract record AgentDecision;

/// <summary>The agent is done and produced its final answer.</summary>
public sealed record AgentFinish(string Output) : AgentDecision;

/// <summary>The agent wants to call one or more tools before answering.</summary>
public sealed record AgentAction(IReadOnlyList<ToolCall> Calls) : AgentDecision
{
    /// <summary>Creates a single-call action.</summary>
    public AgentAction(ToolCall call) : this(new[] { call }) { }
}

/// <summary>One iteration of the agent loop: the decision and, when applicable, the tool observation.</summary>
public sealed record AgentStep(AgentDecision Decision, IReadOnlyList<ToolOutput> Observations);

/// <summary>The final result of an agent run.</summary>
public sealed record AgentResult(string Output, IReadOnlyList<AgentStep> Steps, bool HitMaxIterations);

/// <summary>The inputs an agent sees when planning.</summary>
public sealed class AgentState
{
    private static readonly IReadOnlyList<AgentStep> EmptySteps = new List<AgentStep>();

    /// <summary>The current user input / task.</summary>
    public string Input { get; init; } = string.Empty;

    /// <summary>Steps taken so far (decisions + observations).</summary>
    public IReadOnlyList<AgentStep> Steps { get; init; } = EmptySteps;

    /// <summary>Conversation history loaded from memory, if any.</summary>
    public IReadOnlyList<ChatMessage> History { get; init; } = Array.Empty<ChatMessage>();
}

/// <summary>An agent: given the state so far, decides the next step (call tools or finish).</summary>
public interface IAgent
{
    /// <summary>The agent's name (used in traces and multi-agent routing).</summary>
    string Name { get; }

    /// <summary>Produces the next decision.</summary>
    Task<AgentDecision> PlanAsync(AgentState state, CancellationToken cancellationToken = default);
}
