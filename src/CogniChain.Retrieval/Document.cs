namespace CogniChain.Retrieval;

/// <summary>A unit of retrievable content with optional metadata.</summary>
public sealed class Document
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyMetadata = new Dictionary<string, object?>();

    /// <summary>Creates a document.</summary>
    public Document(string text, IReadOnlyDictionary<string, object?>? metadata = null)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Metadata = metadata ?? EmptyMetadata;
    }

    /// <summary>The document content.</summary>
    public string Text { get; }

    /// <summary>Free-form metadata (source, title, chunk index, ...).</summary>
    public IReadOnlyDictionary<string, object?> Metadata { get; }

    /// <summary>Returns a copy with additional metadata.</summary>
    public Document WithMetadata(string key, object? value)
    {
        var meta = new Dictionary<string, object?>(Metadata) { [key] = value };
        return new Document(Text, meta);
    }
}
