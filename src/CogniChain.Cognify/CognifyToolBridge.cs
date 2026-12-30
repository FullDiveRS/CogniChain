using System.Text.Json.Nodes;
using Cognify.Core;
using Cognify.Tools;
using CogniChain.Core;

namespace CogniChain.Cognify;

/// <summary>
/// Bridges tools in both directions: CogniChain tools registered into a Mind's
/// cognitive cycle (so the offline brain can call them natively), and Cognify
/// built-in tools exposed to CogniChain agents.
/// </summary>
public static class CognifyToolBridge
{
    /// <summary>
    /// Registers CogniChain tools into the Mind, where Cognify's tool module
    /// may invoke them during cognitive cycles when the user's text matches.
    /// </summary>
    public static void AttachTools(this Mind mind, IEnumerable<global::CogniChain.Agents.ITool> tools, bool manualOnly = false)
    {
        if (mind.Tools is null)
            throw new InvalidOperationException(
                "The mind was built without tools. Enable them with MindBuilder.WithTools().");
        foreach (var tool in tools)
        {
            mind.Tools.Registry.Register(new ChainToolAdapter(tool, manualOnly));
        }
    }

    /// <summary>Wraps a CogniChain tool so a Mind can execute it.</summary>
    public static ITool AsCognifyTool(global::CogniChain.Agents.ITool tool, bool manualOnly = false)
        => new ChainToolAdapter(tool, manualOnly);

    /// <summary>Wraps a Cognify tool so CogniChain agents can execute it.</summary>
    public static global::CogniChain.Agents.ITool AsChainTool(ITool tool)
        => new CognifyToolAdapter(tool);
}

/// <summary>Adapts a CogniChain <c>ITool</c> to Cognify's tool contract.</summary>
public sealed class ChainToolAdapter : ITool
{
    private readonly global::CogniChain.Agents.ITool _inner;

    /// <summary>Creates the adapter.</summary>
    public ChainToolAdapter(global::CogniChain.Agents.ITool inner, bool manualOnly = false)
    {
        _inner = inner;
        ManualOnly = manualOnly;
    }

    /// <inheritdoc />
    public string Name => _inner.Name;

    /// <inheritdoc />
    public string Description => _inner.Description;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Parameters => ParameterNamesFromSchema(_inner.ParametersJson);

    /// <inheritdoc />
    public IReadOnlyList<string> Triggers { get; } = Array.Empty<string>();

    /// <inheritdoc />
    public bool ManualOnly { get; }

    /// <inheritdoc />
    public ToolResult Execute(ToolInvocation invocation)
    {
        var argsJson = BuildArgumentsJson(invocation);
        var output = _inner
            .RunAsync(argsJson, new global::CogniChain.Agents.ToolContext(invocation.RawInput))
            .GetAwaiter().GetResult();
        return output.IsError ? ToolResult.Fail(output.Content) : ToolResult.Ok(output.Content);
    }

    private static string BuildArgumentsJson(ToolInvocation invocation)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in invocation.Arguments) obj[key] = value;
        return obj.ToJsonString();
    }

    private static IReadOnlyDictionary<string, string> ParameterNamesFromSchema(string schemaJson)
    {
        var properties = JsonNode.Parse(schemaJson)?["properties"]?.AsObject();
        if (properties is null) return new Dictionary<string, string>();
        return properties.ToDictionary(
            kv => kv.Key,
            kv => kv.Value?["type"]?.GetValue<string>() ?? "string");
    }
}

/// <summary>Adapts a Cognify tool to the CogniChain tool contract.</summary>
public sealed class CognifyToolAdapter : global::CogniChain.Agents.ITool
{
    private readonly ITool _inner;

    /// <summary>Creates the adapter.</summary>
    public CognifyToolAdapter(ITool inner) => _inner = inner;

    /// <inheritdoc />
    public string Name => _inner.Name;

    /// <inheritdoc />
    public string Description => _inner.Description;

    /// <inheritdoc />
    public string ParametersJson => BuildSchema(_inner.Parameters);

    /// <inheritdoc />
    public Task<global::CogniChain.Agents.ToolOutput> RunAsync(
        string argumentsJson, global::CogniChain.Agents.ToolContext context)
    {
        var arguments = ParseArguments(argumentsJson);
        var invocation = new ToolInvocation
        {
            ToolName = _inner.Name,
            Arguments = arguments,
            RawInput = context.RawInput,
        };
        var result = _inner.Execute(invocation);
        var output = result.Success
            ? global::CogniChain.Agents.ToolOutput.Ok(result.Output)
            : global::CogniChain.Agents.ToolOutput.Fail(result.Output);
        return Task.FromResult(output);
    }

    private static IReadOnlyDictionary<string, string> ParseArguments(string argumentsJson)
    {
        var node = JsonNode.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson)?.AsObject();
        if (node is null) return new Dictionary<string, string>();
        return node.ToDictionary(kv => kv.Key, kv => kv.Value?.ToJsonString().Trim('"') ?? string.Empty);
    }

    private static string BuildSchema(IReadOnlyDictionary<string, string> parameters)
    {
        var properties = new JsonObject();
        foreach (var (name, type) in parameters) properties[name] = new JsonObject { ["type"] = type };
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };
        if (properties.Count > 0)
        {
            var required = new JsonArray();
            foreach (var name in properties.Select(p => p.Key)) required.Add(name);
            schema["required"] = required;
        }
        return schema.ToJsonString();
    }
}
