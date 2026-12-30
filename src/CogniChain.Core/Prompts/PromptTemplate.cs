using System.Text;

namespace CogniChain.Core;

/// <summary>
/// A text prompt template with <c>{variable}</c> placeholders.
/// Use <c>{{</c> and <c>}}</c> for literal braces.
/// </summary>
public sealed class PromptTemplate : IRunnable<IReadOnlyDictionary<string, object?>, string>
{
    private static readonly IReadOnlyDictionary<string, object?> Empty = new Dictionary<string, object?>();

    private readonly IReadOnlyDictionary<string, object?> _partials;

    /// <summary>Creates a template from <paramref name="template"/> text.</summary>
    public PromptTemplate(string template, IReadOnlyDictionary<string, object?>? partials = null, string? name = null)
    {
        Template = template ?? throw new ArgumentNullException(nameof(template));
        _partials = partials ?? Empty;
        Variables = ParseVariables(template);
        Name = name ?? "prompt";
    }

    /// <summary>The raw template text.</summary>
    public string Template { get; }

    /// <summary>The name recorded in traces.</summary>
    public string Name { get; }

    /// <summary>The variable names referenced by the template, in order of first use.</summary>
    public IReadOnlyList<string> Variables { get; }

    /// <summary>Creates a template.</summary>
    public static PromptTemplate Create(string template) => new(template);

    /// <summary>Returns a template with pre-bound variables (overridden at format time).</summary>
    public PromptTemplate Partial(params (string Key, object? Value)[] items)
        => new(Template, Merge(_partials, Vars.Of(items)), Name);

    /// <summary>Renders the template with the given variables.</summary>
    public string Format(IReadOnlyDictionary<string, object?> variables)
    {
        var merged = Merge(_partials, variables);
        return Render(merged);
    }

    /// <inheritdoc />
    public Task<string> InvokeAsync(
        IReadOnlyDictionary<string, object?> input,
        RunnableConfig? config = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Format(input));

    private string Render(IReadOnlyDictionary<string, object?> variables)
    {
        var sb = new StringBuilder(Template.Length + 64);
        var i = 0;
        while (i < Template.Length)
        {
            var c = Template[i];
            if (c == '{')
            {
                if (i + 1 < Template.Length && Template[i + 1] == '{') { sb.Append('{'); i += 2; continue; }
                var end = Template.IndexOf('}', i + 1);
                if (end < 0)
                    throw new TemplateFormatException(
                        $"Template '{Name}' has an unclosed '{{' at position {i}. Use '{{{{' for a literal brace.");
                var varName = Template[(i + 1)..end].Trim();
                if (varName.Length == 0 || !IsValidName(varName))
                    throw new TemplateFormatException(
                        $"Template '{Name}' contains invalid placeholder '{Template[i..(end + 1)]}'. " +
                        "Expected {{variable_name}} syntax.");
                if (!variables.TryGetValue(varName, out var value) || value is null)
                    throw new TemplateFormatException(
                        $"Template '{Name}' requires variable '{varName}' but it was not supplied. " +
                        $"Supplied: [{string.Join(", ", variables.Keys)}].");
                sb.Append(value.ToString());
                i = end + 1;
            }
            else if (c == '}')
            {
                if (i + 1 < Template.Length && Template[i + 1] == '}') { sb.Append('}'); i += 2; continue; }
                throw new TemplateFormatException(
                    $"Template '{Name}' has an unexpected '}}' at position {i}. Use '}}}}' for a literal brace.");
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

    private static IReadOnlyList<string> ParseVariables(string template)
    {
        var names = new List<string>();
        var i = 0;
        while (i < template.Length)
        {
            var c = template[i];
            if (c == '{')
            {
                if (i + 1 < template.Length && template[i + 1] == '{') { i += 2; continue; }
                var end = template.IndexOf('}', i + 1);
                if (end < 0)
                    throw new TemplateFormatException($"Template has an unclosed '{{' at position {i}.");
                var varName = template[(i + 1)..end].Trim();
                if (varName.Length == 0 || !IsValidName(varName))
                    throw new TemplateFormatException(
                        $"Template contains invalid placeholder '{template[i..(end + 1)]}'.");
                if (!names.Contains(varName)) names.Add(varName);
                i = end + 1;
            }
            else if (c == '}')
            {
                if (i + 1 < template.Length && template[i + 1] == '}') { i += 2; continue; }
                throw new TemplateFormatException($"Template has an unexpected '}}' at position {i}.");
            }
            else i++;
        }
        return names;
    }

    private static bool IsValidName(string name)
    {
        if (!(char.IsLetter(name[0]) || name[0] == '_')) return false;
        return name.Skip(1).All(ch => char.IsLetterOrDigit(ch) || ch == '_');
    }

    private static IReadOnlyDictionary<string, object?> Merge(
        IReadOnlyDictionary<string, object?> first, IReadOnlyDictionary<string, object?> second)
    {
        if (first.Count == 0) return second;
        var merged = new Dictionary<string, object?>(first);
        foreach (var (key, value) in second) merged[key] = value;
        return merged;
    }
}
