using System.Text.Json.Nodes;
using CogniChain.Core;

namespace CogniChain.Agents;

/// <summary>
/// An agent that uses the model's NATIVE function-calling capability:
/// tools are advertised in the request and the model answers with structured
/// tool_calls instead of a text protocol.
/// </summary>
public sealed class ToolCallingAgent : IAgent
{
    private readonly IChatModel _model;
    private readonly IReadOnlyList<ToolDefinition> _definitions;
    private readonly ChatOptions? _options;
    private readonly string _systemPrompt;

    /// <summary>Creates a tool-calling agent.</summary>
    public ToolCallingAgent(IChatModel model, IEnumerable<ITool> tools, string? persona = null, ChatOptions? options = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        Tools = tools.ToArray();
        _definitions = Tools.Select(t => new ToolDefinition(t.Name, t.Description, t.ParametersJson)).ToArray();
        _systemPrompt = persona
            ?? "You are a helpful agent. Use the available tools when they help answer the request, "
               + "then give the user a clear final answer.";
        _options = options;
    }

    /// <inheritdoc />
    public string Name { get; init; } = "tool-calling-agent";

    /// <summary>The tools the agent may call.</summary>
    public IReadOnlyList<ITool> Tools { get; }

    /// <inheritdoc />
    public async Task<AgentDecision> PlanAsync(AgentState state, CancellationToken cancellationToken = default)
    {
        var messages = new List<ChatMessage> { ChatMessage.System(_systemPrompt) };
        messages.AddRange(state.History);
        messages.Add(ChatMessage.User(state.Input));

        foreach (var step in state.Steps)
        {
            if (step.Decision is AgentAction action)
            {
                var calls = action.Calls.ToList();
                messages.Add(ChatMessage.AssistantWithToolCalls(calls));
                for (var i = 0; i < calls.Count && i < step.Observations.Count; i++)
                {
                    messages.Add(ChatMessage.Tool(step.Observations[i].Content, calls[i].Id, calls[i].Name));
                }
            }
        }

        var options = _options is null ? new ChatOptions() : new ChatOptions(_options);
        options.Tools = _definitions;
        options.ToolChoice = "auto";

        var result = await _model.InvokeAsync(new ChatRequest(messages, options), null, cancellationToken);

        if (result.Message.ToolCalls is { Count: > 0 } requestedCalls)
            return new AgentAction(requestedCalls);

        return new AgentFinish(string.IsNullOrWhiteSpace(result.Text)
            ? "(the model returned no content)"
            : result.Text.Trim());
    }

    /// <summary>Normalizes loose model arguments (e.g. bare strings) into a JSON object.</summary>
    internal static ToolCall NormalizeCall(ToolCall call)
    {
        var trimmed = call.ArgumentsJson?.Trim() ?? "{}";
        if (trimmed.StartsWith('{'))
        {
            try
            {
                JsonNode.Parse(trimmed);
                return call;
            }
            catch
            {
                // fall through
            }
        }
        var wrapped = new JsonObject { ["input"] = trimmed };
        return new ToolCall(call.Id, call.Name, wrapped.ToJsonString());
    }
}
