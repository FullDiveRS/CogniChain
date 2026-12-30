namespace CogniChain.Core;

/// <summary>
/// Parses a model's chat result into a typed value — the LangChain
/// OutputParser equivalent. Input is the full <see cref="ChatResult"/>.
/// </summary>
public interface IOutputParser<T> : IRunnable<ChatResult, T>
{
}

/// <summary>Returns the assistant message text unchanged.</summary>
public sealed class TextOutputParser : IOutputParser<string>
{
    /// <inheritdoc />
    public Task<string> InvokeAsync(ChatResult input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
        => Task.FromResult(input.Text);
}

/// <summary>Splits a comma-separated reply into a list of trimmed items.</summary>
public sealed class CommaSeparatedListOutputParser : IOutputParser<IReadOnlyList<string>>
{
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> InvokeAsync(ChatResult input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var items = input.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0)
            .ToArray();
        return Task.FromResult<IReadOnlyList<string>>(items);
    }
}

/// <summary>Parses a numbered list reply ("1. apples", "2) pears", ...) into items.</summary>
public sealed class NumberedListOutputParser : IOutputParser<IReadOnlyList<string>>
{
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> InvokeAsync(ChatResult input, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var items = new List<string>();
        foreach (var line in input.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = System.Text.RegularExpressions.Regex.Match(line, @"^\s*\d+\s*[.)]\s*(.+?)\s*$");
            if (match.Success) items.Add(match.Groups[1].Value);
        }
        return Task.FromResult<IReadOnlyList<string>>(items);
    }
}
