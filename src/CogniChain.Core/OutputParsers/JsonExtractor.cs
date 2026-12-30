namespace CogniChain.Core;

/// <summary>
/// Extracts the first JSON value (object or array) from free-form model text,
/// tolerating markdown code fences and surrounding prose.
/// </summary>
public static class JsonExtractor
{
    /// <summary>
    /// Returns the JSON substring, or null when the text contains none.
    /// </summary>
    public static string? Extract(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        // 1. Prefer a fenced block: ```json ... ``` (or ``` ... ```).
        var fenceStart = text.IndexOf("```", StringComparison.Ordinal);
        if (fenceStart >= 0)
        {
            var contentStart = text.IndexOf('\n', fenceStart);
            if (contentStart >= 0)
            {
                var fenceEnd = text.IndexOf("```", contentStart + 1, StringComparison.Ordinal);
                if (fenceEnd > contentStart)
                {
                    var candidate = text[(contentStart + 1)..fenceEnd].Trim();
                    var parsed = Scan(candidate);
                    if (parsed is not null) return parsed;
                }
            }
        }

        // 2. Fall back to the first balanced JSON value in the raw text.
        return Scan(text);
    }

    private static string? Scan(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '{' && text[i] != '[') continue;
            var end = FindBalancedEnd(text, i);
            if (end < 0) continue;
            return text[i..(end + 1)];
        }
        return null;
    }

    private static int FindBalancedEnd(string text, int start)
    {
        var open = text[start];
        var close = open == '{' ? '}' : ']';
        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"') inString = true;
            else if (c == open) depth++;
            else if (c == close)
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }
}
