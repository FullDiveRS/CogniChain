using System.ComponentModel;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

namespace CogniChain.Core;

/// <summary>
/// Generates a JSON Schema (draft 2020 subset) from a C# type via reflection —
/// the schema contract used by <see cref="StructuredOutputParser{T}"/> and
/// native function-calling tool definitions.
/// </summary>
public static class JsonSchemaGenerator
{
    /// <summary>Generates the object schema for <typeparamref name="T"/>.</summary>
    public static JsonObject FromType<T>(int maxDepth = 6)
        => BuildObject(typeof(T), new NullabilityInfoContext(), 0, maxDepth);

    /// <summary>Generates the object schema for a runtime type.</summary>
    public static JsonObject FromType(Type type, int maxDepth = 6)
        => BuildObject(type, new NullabilityInfoContext(), 0, maxDepth);

    private static JsonObject BuildObject(Type type, NullabilityInfoContext ctx, int depth, int maxDepth)
    {
        var schema = new JsonObject { ["type"] = "object" };
        var properties = new JsonObject();
        var required = new JsonArray();

        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetIndexParameters().Length > 0) continue;

            var nullInfo = ctx.Create(prop);
            var propSchema = DescribeType(prop.PropertyType, nullInfo, ctx, depth + 1, maxDepth)
                ?? new JsonObject { ["type"] = "string" };

            var description = prop.GetCustomAttribute<DescriptionAttribute>()?.Description;
            if (!string.IsNullOrEmpty(description)) propSchema["description"] = description;

            properties[prop.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? prop.Name] = propSchema;

            var isRequired =
                (prop.PropertyType.IsValueType && Nullable.GetUnderlyingType(prop.PropertyType) is null)
                || nullInfo.WriteState != NullabilityState.Nullable;
            if (isRequired) required.Add(prop.Name);
        }

        schema["properties"] = properties;
        if (required.Count > 0) schema["required"] = required;
        schema["additionalProperties"] = false;
        return schema;
    }

    private static JsonObject? DescribeType(Type type, NullabilityInfo? info, NullabilityInfoContext ctx, int depth, int maxDepth)
    {
        if (depth > maxDepth)
            return new JsonObject { ["type"] = "string", ["description"] = "(nesting depth limit reached)" };

        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return DescribeType(underlying, info, ctx, depth + 1, maxDepth);

        if (TryUnwrapEnumerable(type, out var element))
        {
            var items = DescribeType(element, null, ctx, depth + 1, maxDepth)
                ?? new JsonObject { ["type"] = "string" };
            return new JsonObject { ["type"] = "array", ["items"] = items };
        }

        if (type == typeof(string)) return new JsonObject { ["type"] = "string" };
        if (type == typeof(bool)) return new JsonObject { ["type"] = "boolean" };
        if (type.IsEnum)
        {
            var names = new JsonArray();
            foreach (var name in Enum.GetNames(type)) names.Add(name);
            return new JsonObject { ["type"] = "string", ["enum"] = names };
        }
        if (type == typeof(char) || type == typeof(Guid) || type == typeof(DateTime)
            || type == typeof(DateTimeOffset) || type == typeof(TimeSpan)
            || type == typeof(DateOnly) || type == typeof(TimeOnly))
            return new JsonObject { ["type"] = "string" };
        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort)
            || type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong))
            return new JsonObject { ["type"] = "integer" };
        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
            return new JsonObject { ["type"] = "number" };

        if (IsStringDictionary(type, out var valueEntryType))
        {
            var described = valueEntryType is null
                ? null
                : DescribeType(valueEntryType, null, ctx, depth + 1, maxDepth);
            var additional = described is not null ? (JsonNode)described : JsonValue.Create(true)!;
            return new JsonObject { ["type"] = "object", ["additionalProperties"] = additional };
        }

        if (type.IsClass && !type.IsAbstract && !typeof(System.Collections.ICollection).IsAssignableFrom(type))
            return BuildObject(type, ctx, depth, maxDepth);

        // Unsupported type: fall back to string so the schema stays valid.
        return new JsonObject { ["type"] = "string" };
    }

    private static bool TryUnwrapEnumerable(Type type, out Type element)
    {
        element = null!;
        if (type == typeof(string)) return false;
        foreach (var iface in type.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                element = iface.GetGenericArguments()[0];
                return true;
            }
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            element = type.GetGenericArguments()[0];
            return true;
        }
        return false;
    }

    private static bool IsStringDictionary(Type type, out Type? valueEntryType)
    {
        valueEntryType = null;
        foreach (var iface in type.GetInterfaces().Append(type))
        {
            if (!iface.IsGenericType) continue;
            var def = iface.GetGenericTypeDefinition();
            var args = iface.GetGenericArguments();
            if (args.Length == 2 && args[0] == typeof(string) &&
                (def == typeof(IDictionary<,>) || def == typeof(IReadOnlyDictionary<,>)))
            {
                valueEntryType = args[1];
                return true;
            }
        }
        return false;
    }
}
