using System.Text.Json.Nodes;
using CogniChain.Core;

namespace CogniChain.Agents;

/// <summary>
/// Exposes one agent as a tool that other agents can call — the building
/// block of hierarchical (supervisor → specialist) teams.
/// </summary>
public sealed class AgentAsTool : ITool
{
    private readonly AgentExecutor _agent;

    /// <summary>Creates an agent-tool.</summary>
    /// <param name="agent">The agent to wrap.</param>
    /// <param name="name">Tool name (defaults to the agent's name).</param>
    /// <param name="description">Tool description (defaults to a generic one).</param>
    public AgentAsTool(AgentExecutor agent, string? name = null, string? description = null)
    {
        _agent = agent ?? throw new ArgumentNullException(nameof(agent));
        Name = name ?? agent.Name;
        Description = description ?? $"Delegate the task to the '{agent.Name}' specialist agent and return its answer.";
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public string Description { get; }

    /// <inheritdoc />
    public string ParametersJson { get; } =
        "{\"type\":\"object\",\"properties\":{\"input\":{\"type\":\"string\",\"description\":\"The complete task for the specialist agent\"}},\"required\":[\"input\"],\"additionalProperties\":false}";

    /// <inheritdoc />
    public async Task<ToolOutput> RunAsync(string argumentsJson, ToolContext context)
    {
        var task = ExtractTask(argumentsJson, context.RawInput);
        var result = await _agent.InvokeAsync(task, null, context.CancellationToken);
        return ToolOutput.Ok(result.Output);
    }

    private static string ExtractTask(string argumentsJson, string fallback)
    {
        try
        {
            var node = JsonNode.Parse(argumentsJson)?.AsObject();
            if (node is not null && node.TryGetPropertyValue("input", out var value) && value is not null)
            {
                return value.ToJsonString().Trim('"');
            }
        }
        catch
        {
            // fall back to the raw caller input
        }
        return fallback;
    }
}

/// <summary>
/// Runs agents in sequence: each specialist receives the previous specialist's
/// output as its input; the last agent's answer is returned.
/// </summary>
public sealed class AgentPipeline : IRunnable<string, string>
{
    private readonly IReadOnlyList<AgentExecutor> _agents;

    /// <summary>Creates a sequential pipeline.</summary>
    public AgentPipeline(params AgentExecutor[] agents)
    {
        if (agents.Length == 0) throw new ArgumentException("An AgentPipeline needs at least one agent.");
        _agents = agents;
    }

    /// <inheritdoc />
    public async Task<string> InvokeAsync(
        string input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var current = input;
        foreach (var agent in _agents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await agent.InvokeAsync(current, config, cancellationToken);
            current = result.Output;
        }
        return current;
    }
}

/// <summary>
/// A supervisor multi-agent team: a router model decides which specialist
/// handles the task next (or declares the work finished), specialists run as
/// full agent executors, and their outputs accumulate in a shared transcript.
/// </summary>
public sealed class SupervisorTeam : IRunnable<string, string>
{
    private readonly IChatModel _router;
    private readonly IReadOnlyDictionary<string, AgentExecutor> _members;

    /// <summary>Creates a supervisor team.</summary>
    /// <param name="router">Model that selects the next specialist (or finishes).</param>
    /// <param name="members">Named specialists (names must be tool-callable identifiers).</param>
    /// <param name="maxRounds">Safety bound on delegation rounds.</param>
    /// <param name="instructions">Extra routing instructions.</param>
    public SupervisorTeam(
        IChatModel router,
        IReadOnlyDictionary<string, AgentExecutor> members,
        int maxRounds = 6,
        string? instructions = null)
    {
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _members = members ?? throw new ArgumentNullException(nameof(members));
        MaxRounds = Math.Max(1, maxRounds);
        Instructions = instructions;
    }

    /// <summary>The maximum number of delegation rounds.</summary>
    public int MaxRounds { get; }

    /// <summary>Extra routing instructions.</summary>
    public string? Instructions { get; }

    /// <inheritdoc />
    public async Task<string> InvokeAsync(
        string input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var transcript = string.Empty;
        var lastMemberOutput = string.Empty;

        for (var round = 0; round < MaxRounds; round++)
        {
            var decision = await RouteAsync(input, transcript, config, cancellationToken);
            if (decision.Finish) return decision.Answer;

            var memberName = decision.Member!;
            if (!_members.TryGetValue(memberName, out var member))
            {
                return $"Routing error: no specialist named '{memberName}'.";
            }

            var task = round == 0
                ? input
                : $"{input}\n\nProgress so far:\n{transcript.Trim()}";
            var result = await member.InvokeAsync(task, config, cancellationToken);
            lastMemberOutput = result.Output;
            transcript += $"[{memberName}] {result.Output}\n";
        }

        return lastMemberOutput.Length > 0
            ? lastMemberOutput
            : "The team reached its round limit without producing an answer.";
    }

    private async Task<(bool Finish, string Answer, string? Member)> RouteAsync(
        string input, string transcript, RunnableConfig? config, CancellationToken ct)
    {
        var memberList = string.Join("\n", _members.Keys.Select(k => $"- {k}"));
        var system =
            $"You are the supervisor of a team of specialist agents.\nAvailable members:\n{memberList}\n\n"
            + "Reply with EXACTLY ONE line:\n"
            + "NEXT: <member name>  — to delegate the next step to that member\n"
            + "FINISH: <the final answer for the user>  — when the task is complete\n"
            + (Instructions ?? "");

        var user = $"Task: {input}\n"
                   + (transcript.Length == 0 ? "" : $"\nProgress so far:\n{transcript.Trim()}");

        var request = new ChatRequest(new[] { ChatMessage.System(system), ChatMessage.User(user) });
        var result = await _router.InvokeAsync(request, config, ct);
        return ParseRoute(result.Text, _members.Keys);
    }

    internal static (bool Finish, string Answer, string? Member) ParseRoute(string text, IEnumerable<string> members)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("FINISH:", StringComparison.OrdinalIgnoreCase))
                return (true, line["FINISH:".Length..].Trim(), null);

            if (line.StartsWith("NEXT:", StringComparison.OrdinalIgnoreCase))
            {
                var name = line["NEXT:".Length..].Trim().Trim('`', '.', '*', '"');
                var match = members.FirstOrDefault(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase));
                if (match is not null) return (false, string.Empty, match);
            }
        }
        return (true, text.Trim(), null);
    }
}
