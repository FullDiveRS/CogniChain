namespace CogniChain.Core;

/// <summary>Base exception for all errors raised by CogniChain.</summary>
public class CogniChainException : Exception
{
    /// <summary>Creates the exception.</summary>
    public CogniChainException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when a prompt template has invalid syntax or references a variable
/// that was not supplied.
/// </summary>
public sealed class TemplateFormatException : CogniChainException
{
    /// <summary>Creates the exception.</summary>
    public TemplateFormatException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when a model output cannot be parsed into the requested form.
/// Carries the raw output so callers can log or retry with a different prompt.
/// </summary>
public sealed class OutputParserException : CogniChainException
{
    /// <summary>The raw model output that failed to parse, if available.</summary>
    public string? RawOutput { get; }

    /// <summary>Creates the exception.</summary>
    public OutputParserException(string message, string? rawOutput = null, Exception? innerException = null)
        : base(message, innerException)
    {
        RawOutput = rawOutput;
    }
}

/// <summary>Thrown when an agent requests a tool that is not registered.</summary>
public sealed class ToolNotFoundException : CogniChainException
{
    /// <summary>The name of the missing tool.</summary>
    public string ToolName { get; }

    /// <summary>Creates the exception.</summary>
    public ToolNotFoundException(string toolName)
        : base($"Tool '{toolName}' is not registered. Available tools: see the tool registry.")
    {
        ToolName = toolName;
    }
}
