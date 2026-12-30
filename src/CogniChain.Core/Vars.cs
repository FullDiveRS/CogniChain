namespace CogniChain.Core;

/// <summary>Helpers for building prompt variable dictionaries.</summary>
public static class Vars
{
    /// <summary>Creates a variable dictionary from key/value tuples.</summary>
    public static IReadOnlyDictionary<string, object?> Of(params (string Key, object? Value)[] items)
    {
        var dict = new Dictionary<string, object?>(items.Length);
        foreach (var (key, value) in items) dict[key] = value;
        return dict;
    }

    /// <summary>Creates an empty mutable variable dictionary (handy to accumulate).</summary>
    public static Dictionary<string, object?> New() => new();
}
