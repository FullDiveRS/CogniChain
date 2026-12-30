using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CogniChain.Core;

namespace CogniChain.Agents;

/// <summary>Runtime context passed to a tool invocation.</summary>
public sealed class ToolContext
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyMetadata = new Dictionary<string, object?>();

    /// <summary>Creates a context.</summary>
    public ToolContext(string rawInput = "", CancellationToken cancellationToken = default)
    {
        RawInput = rawInput;
        CancellationToken = cancellationToken;
        Metadata = EmptyMetadata;
    }

    /// <summary>The user input that triggered the agent run.</summary>
    public string RawInput { get; init; }

    /// <summary>Cancellation for the tool.</summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>Extra data flowing from the executor.</summary>
    public IReadOnlyDictionary<string, object?> Metadata { get; init; }
}

/// <summary>The outcome of a tool run.</summary>
public sealed record ToolOutput(string Content, bool IsError = false)
{
    /// <summary>A successful output.</summary>
    public static ToolOutput Ok(string content) => new(content, false);

    /// <summary>A failed output (fed back to the agent as an error observation).</summary>
    public static ToolOutput Fail(string error) => new(error, true);
}

/// <summary>
/// A callable capability an agent can use — the LangChain BaseTool equivalent.
/// The arguments JSON is a JSON object matching <see cref="ParametersJson"/>.
/// </summary>
public interface ITool
{
    /// <summary>Short, lowercase, unique name used by the model to call the tool.</summary>
    string Name { get; }

    /// <summary>One-line description the model reads to decide when to use the tool.</summary>
    string Description { get; }

    /// <summary>JSON schema of the arguments object.</summary>
    string ParametersJson { get; }

    /// <summary>Runs the tool. Implementations should return, not throw, for bad input.</summary>
    Task<ToolOutput> RunAsync(string argumentsJson, ToolContext context);
}

/// <summary>Creates a tool from a delegate.</summary>
public sealed class LambdaTool : ITool
{
    private readonly Func<string, ToolContext, Task<ToolOutput>> _run;

    /// <summary>Creates a tool from an async handler with a custom JSON schema.</summary>
    public LambdaTool(
        string name,
        string description,
        Func<string, ToolContext, Task<ToolOutput>> run,
        string? parametersJson = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Description = description ?? throw new ArgumentNullException(nameof(description));
        _run = run ?? throw new ArgumentNullException(nameof(run));
        ParametersJson = parametersJson ?? DefaultParameters();
    }

    /// <summary>Creates a tool from a sync string→string handler.</summary>
    public LambdaTool(string name, string description, Func<string, string> run, string? parametersJson = null)
        : this(name, description, (args, _) => Task.FromResult(ToolOutput.Ok(run(args))), parametersJson)
    {
    }

    /// <summary>Creates a tool from a sync handler returning a <see cref="ToolOutput"/>.</summary>
    public LambdaTool(string name, string description, Func<string, ToolOutput> run, string? parametersJson = null)
        : this(name, description, (args, _) => Task.FromResult(run(args)), parametersJson)
    {
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public string Description { get; }

    /// <inheritdoc />
    public string ParametersJson { get; }

    /// <inheritdoc />
    public async Task<ToolOutput> RunAsync(string argumentsJson, ToolContext context)
    {
        try
        {
            return await _run(argumentsJson, context);
        }
        catch (Exception ex)
        {
            return ToolOutput.Fail($"Tool '{Name}' failed: {ex.Message}");
        }
    }

    /// <summary>The default schema: a single required string argument named "input".</summary>
    public static string DefaultParameters() =>
        "{\"type\":\"object\",\"properties\":{\"input\":{\"type\":\"string\"}},\"required\":[\"input\"],\"additionalProperties\":false}";
}

/// <summary>A named collection of tools an agent may call.</summary>
public sealed class ToolRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ITool> _tools = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers a tool (overwrites an existing tool with the same name).</summary>
    public void Register(ITool tool)
    {
        lock (_gate) _tools[tool.Name] = tool;
    }

    /// <summary>Registers several tools.</summary>
    public void RegisterAll(IEnumerable<ITool> tools)
    {
        foreach (var tool in tools) Register(tool);
    }

    /// <summary>Looks a tool up by name.</summary>
    public ITool? Get(string name)
    {
        lock (_gate) return _tools.TryGetValue(name, out var tool) ? tool : null;
    }

    /// <summary>All registered tools.</summary>
    public IReadOnlyList<ITool> All
    {
        get { lock (_gate) return _tools.Values.ToArray(); }
    }

    /// <summary>All tool names.</summary>
    public IReadOnlyList<string> Names
    {
        get { lock (_gate) return _tools.Keys.ToArray(); }
    }

    /// <summary>The number of registered tools.</summary>
    public int Count
    {
        get { lock (_gate) return _tools.Count; }
    }

    /// <summary>Converts every tool into a provider-neutral <see cref="ToolDefinition"/>.</summary>
    public IReadOnlyList<ToolDefinition> ToDefinitions()
        => All.Select(t => new ToolDefinition(t.Name, t.Description, t.ParametersJson)).ToArray();
}

/// <summary>Marks a method as callable by agents (used by <see cref="ToolFactory.FromObject"/>).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ToolMethodAttribute : Attribute
{
    /// <summary>Creates the attribute.</summary>
    public ToolMethodAttribute(string name, string description)
    {
        Name = name;
        Description = description;
    }

    /// <summary>The tool name.</summary>
    public string Name { get; }

    /// <summary>The tool description.</summary>
    public string Description { get; }
}

/// <summary>
/// Builds tools from methods annotated with <see cref="ToolMethodAttribute"/> —
/// CogniChain's equivalent of LangChain's <c>@tool</c> decorator. Parameters
/// become JSON-schema properties; argument values are converted automatically.
/// </summary>
public static class ToolFactory
{
    /// <summary>Extracts every annotated public method of <paramref name="target"/> as a tool.</summary>
    public static IReadOnlyList<ITool> FromObject(object target)
    {
        var tools = new List<ITool>();
        var methods = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        foreach (var method in methods)
        {
            var attribute = method.GetCustomAttribute<ToolMethodAttribute>();
            if (attribute is null) continue;
            tools.Add(FromMethod(target, method, attribute.Name, attribute.Description));
        }
        return tools;
    }

    /// <summary>Creates a tool from one method.</summary>
    public static ITool FromMethod(object target, MethodInfo method, string name, string description)
    {
        var parameters = method.GetParameters();
        var schema = BuildSchema(parameters);
        return new LambdaTool(name, description,
            async (argsJson, context) =>
            {
                var args = JsonNode.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)?.AsObject();
                if (args is null) return ToolOutput.Fail($"Tool '{name}' received invalid JSON arguments.");

                var values = new object?[parameters.Length];
                for (var i = 0; i < parameters.Length; i++)
                {
                    var parameter = parameters[i];
                    var parameterName = parameter.Name!;
                    if (!args.TryGetPropertyValue(parameterName, out var node) || node is null)
                    {
                        if (parameter.HasDefaultValue) { values[i] = parameter.DefaultValue; continue; }
                        return ToolOutput.Fail($"Tool '{name}' requires argument '{parameterName}'.");
                    }
                    try
                    {
                        values[i] = ConvertValue(node, parameter.ParameterType);
                    }
                    catch (Exception ex)
                    {
                        return ToolOutput.Fail($"Tool '{name}' argument '{parameterName}': {ex.Message}");
                    }
                }

                var result = method.Invoke(target, values);
                if (result is Task<ToolOutput> typedTask) return await typedTask;
                if (result is Task<string> stringTask) return ToolOutput.Ok(await stringTask);
                if (result is Task task)
                {
                    await task;
                    return ToolOutput.Ok("done");
                }
                return ToolOutput.Ok(result?.ToString() ?? "done");
            },
            schema);
    }

    private static string BuildSchema(ParameterInfo[] parameters)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var parameter in parameters)
        {
            var propSchema = DescribeType(parameter.ParameterType);
            var description = parameter.GetCustomAttribute<DescriptionAttribute>()?.Description;
            if (!string.IsNullOrEmpty(description)) propSchema["description"] = description;
            properties[parameter.Name!] = propSchema;
            if (!parameter.HasDefaultValue && Nullable.GetUnderlyingType(parameter.ParameterType) is null)
                required.Add(parameter.Name!);
        }
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };
        if (required.Count > 0) schema["required"] = required;
        return schema.ToJsonString();
    }

    private static JsonObject DescribeType(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying) return DescribeType(underlying);
        if (type == typeof(string)) return new JsonObject { ["type"] = "string" };
        if (type == typeof(bool)) return new JsonObject { ["type"] = "boolean" };
        if (type.IsEnum)
        {
            var names = new JsonArray();
            foreach (var name in Enum.GetNames(type)) names.Add(name);
            return new JsonObject { ["type"] = "string", ["enum"] = names };
        }
        if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte))
            return new JsonObject { ["type"] = "integer" };
        if (type == typeof(double) || type == typeof(float) || type == typeof(decimal))
            return new JsonObject { ["type"] = "number" };
        return new JsonObject { ["type"] = "string" };
    }

    private static object? ConvertValue(JsonNode node, Type targetType)
    {
        var text = node.ToJsonString();
        if (targetType == typeof(string)) return node is JsonValue v ? v.ToJsonString().Trim('"') : text;
        if (targetType.IsEnum) return Enum.Parse(targetType, node.GetValue<string>(), ignoreCase: true);
        if (targetType == typeof(bool)) return node.GetValue<bool>();
        if (targetType == typeof(int)) return node.GetValue<int>();
        if (targetType == typeof(long)) return node.GetValue<long>();
        if (targetType == typeof(short)) return node.GetValue<short>();
        if (targetType == typeof(byte)) return node.GetValue<byte>();
        if (targetType == typeof(double)) return node.GetValue<double>();
        if (targetType == typeof(float)) return node.GetValue<float>();
        if (targetType == typeof(decimal)) return node.GetValue<decimal>();
        if (targetType == typeof(DateTime)) return DateTime.Parse(node.GetValue<string>());
        return JsonSerializer.Deserialize(text, targetType, CogniChainJson.ReaderOptions);
    }
}
