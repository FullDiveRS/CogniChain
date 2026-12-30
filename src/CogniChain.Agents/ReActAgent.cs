using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CogniChain.Core;

namespace CogniChain.Agents;

/// <summary>
/// A ReAct (Reason+Act) agent — works with ANY chat model, including offline
/// brains that do not support native function calling: the model is taught a
/// text protocol (Thought / Action / Action Input / Observation) and the
/// executor parses the reply.
/// </summary>
public sealed class ReActAgent : IAgent
{
    private readonly IChatModel _model;
    private readonly ChatOptions? _options;
    private readonly string _systemPrompt;

    /// <summary>Creates a ReAct agent over the given tools.</summary>
    public ReActAgent(IChatModel model, IEnumerable<ITool> tools, string? persona = null, ChatOptions? options = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _options = options;
        Tools = tools.ToArray();
        _systemPrompt = BuildSystemPrompt(persona, Tools);
    }

    /// <inheritdoc />
    public string Name { get; init; } = "react-agent";

    /// <summary>The tools the agent may call.</summary>
    public IReadOnlyList<ITool> Tools { get; }

    /// <inheritdoc />
    public async Task<AgentDecision> PlanAsync(AgentState state, CancellationToken cancellationToken = default)
    {
        var messages = new List<ChatMessage> { ChatMessage.System(_systemPrompt) };
        messages.AddRange(state.History);
        messages.Add(ChatMessage.User(BuildScratchpad(state)));

        var request = new ChatRequest(messages, _options);
        var result = await _model.InvokeAsync(request, null, cancellationToken);
        return ReActParser.Parse(result.Text);
    }

    private static string BuildSystemPrompt(string? persona, IReadOnlyList<ITool> tools)
    {
        var sb = new StringBuilder();
        sb.AppendLine(persona ?? "You are a helpful agent that answers questions by using tools when needed.");
        sb.AppendLine();
        sb.AppendLine("You have access to the following tools:");
        foreach (var tool in tools)
        {
            sb.AppendLine($"- {tool.Name}: {tool.Description}");
            sb.AppendLine($"  Arguments schema: {CompactSchema(tool.ParametersJson)}");
        }
        sb.AppendLine();
        sb.AppendLine("Use EXACTLY this format for every step:");
        sb.AppendLine("Thought: what to do next");
        sb.AppendLine("Action: <one tool name>");
        sb.AppendLine("Action Input: <JSON object with the tool arguments>");
        sb.AppendLine();
        sb.AppendLine("The Observation will be provided to you after each action. "
                      + "When you know the final answer (or no tool can help), reply with:");
        sb.AppendLine("Final Answer: <the answer>");
        sb.AppendLine();
        sb.AppendLine("Never invent an Observation. Never call more than one Action per step. "
                      + "Begin now.");
        return sb.ToString();
    }

    private static string CompactSchema(string schemaJson)
    {
        var node = JsonNode.Parse(schemaJson);
        var properties = node?["properties"]?.AsObject();
        if (properties is null || properties.Count == 0) return "{} (no arguments)";
        return "{" + string.Join(", ", properties.Select(kv => $"{kv.Key}")) + "}";
    }

    private static string BuildScratchpad(AgentState state)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Question: {state.Input}");
        foreach (var step in state.Steps)
        {
            if (step.Decision is AgentAction action)
            {
                foreach (var call in action.Calls)
                {
                    sb.AppendLine($"Action: {call.Name}");
                    sb.AppendLine($"Action Input: {call.ArgumentsJson}");
                }
            }
            for (var i = 0; i < step.Observations.Count; i++)
            {
                sb.AppendLine($"Observation: {Truncate(step.Observations[i].Content)}");
            }
        }
        sb.AppendLine("Thought:");
        return sb.ToString();
    }

    private static string Truncate(string text) => text.Length <= 800 ? text : text[..800] + "…";
}

/// <summary>Parses ReAct protocol output. Internal for tests.</summary>
internal static class ReActParser
{
    private static readonly Regex ActionRegex =
        new(@"Action\s*:\s*(?<name>[^\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ActionInputRegex =
        new(@"Action\s*Input\s*:\s*(?<args>[\s\S]*?)(?=Observation\s*:|Thought\s*:|Final\s*Answer\s*:|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FinalRegex =
        new(@"Final\s*Answer\s*:\s*(?<answer>[\s\S]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Parses a model reply into a decision.</summary>
    public static AgentDecision Parse(string text)
    {
        var final = FinalRegex.Match(text);
        var action = ActionRegex.Match(text);

        // A Final Answer after the last Action wins; an Action after the last
        // Final Answer means the model went back to work.
        var finalIndex = final.Success ? final.Index : int.MaxValue;
        var actionIndex = action.Success ? action.Index : int.MaxValue;

        if (action.Success && actionIndex < finalIndex)
        {
            var name = action.Groups["name"].Value.Trim();
            var args = ActionInputRegex.Match(text[actionIndex..]).Groups["args"].Value.Trim();
            return new AgentAction(NormalizeCall(name, args));
        }

        if (final.Success)
        {
            var answer = final.Groups["answer"].Value.Trim();
            return new AgentFinish(string.IsNullOrEmpty(answer) ? text.Trim() : answer);
        }

        // Neither protocol form: treat the whole reply as the final answer.
        return new AgentFinish(text.Trim());
    }

    private static ToolCall NormalizeCall(string name, string args)
    {
        var trimmed = args.Trim();
        if (trimmed.StartsWith('{'))
        {
            // Keep JSON as-is if it parses; otherwise wrap it defensively.
            try
            {
                JsonNode.Parse(trimmed);
                return new ToolCall(Guid.NewGuid().ToString("N")[..8], name, trimmed);
            }
            catch
            {
                // fall through to plain-string wrapping
            }
        }
        if (trimmed.Length == 0) return new ToolCall(Guid.NewGuid().ToString("N")[..8], name, "{}");

        var wrapped = new JsonObject { ["input"] = trimmed };
        return new ToolCall(Guid.NewGuid().ToString("N")[..8], name, wrapped.ToJsonString());
    }
}
