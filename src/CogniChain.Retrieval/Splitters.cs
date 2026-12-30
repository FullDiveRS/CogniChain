using System.Text;

namespace CogniChain.Retrieval;

/// <summary>Splits documents into embeddable chunks.</summary>
public interface ITextSplitter
{
    /// <summary>Splits one document into chunks (metadata is carried over).</summary>
    IReadOnlyList<Document> Split(Document document);
}

/// <summary>Convenience extensions for splitters.</summary>
public static class TextSplitterExtensions
{
    /// <summary>Splits many documents.</summary>
    public static IReadOnlyList<Document> SplitAll(this ITextSplitter splitter, IEnumerable<Document> documents)
        => documents.SelectMany(splitter.Split).ToArray();
}

/// <summary>Splits on a separator, then packs units into chunks of at most <see cref="ChunkSize"/> characters.</summary>
public sealed class CharacterTextSplitter : ITextSplitter
{
    /// <summary>Creates a splitter.</summary>
    /// <param name="chunkSize">Maximum chunk length in characters.</param>
    /// <param name="overlap">Characters of context repeated at the start of each hard-split chunk.</param>
    /// <param name="separator">The unit separator (e.g. "\n\n" for paragraphs).</param>
    public CharacterTextSplitter(int chunkSize = 1000, int overlap = 0, string separator = "\n\n")
    {
        if (chunkSize < 1) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        if (overlap < 0 || overlap >= chunkSize) throw new ArgumentOutOfRangeException(nameof(overlap));
        ChunkSize = chunkSize;
        Overlap = overlap;
        Separator = separator;
    }

    /// <summary>Maximum chunk length.</summary>
    public int ChunkSize { get; }

    /// <summary>Overlap between hard-split chunks.</summary>
    public int Overlap { get; }

    /// <summary>The separator defining split units.</summary>
    public string Separator { get; }

    /// <inheritdoc />
    public IReadOnlyList<Document> Split(Document document)
    {
        var units = Separator.Length == 0
            ? new[] { document.Text }
            : document.Text.Split(new[] { Separator }, StringSplitOptions.None);

        var chunks = new List<string>();
        var current = new StringBuilder();

        foreach (var unit in units)
        {
            var piece = unit.Trim();
            if (piece.Length == 0) continue;

            if (piece.Length > ChunkSize)
            {
                Flush(current, chunks);
                chunks.AddRange(HardSplit(piece));
                continue;
            }

            if (current.Length > 0 && current.Length + Separator.Length + piece.Length > ChunkSize)
                Flush(current, chunks);

            if (current.Length > 0) current.Append(Separator);
            current.Append(piece);
        }
        Flush(current, chunks);

        var result = new List<Document>(chunks.Count);
        for (var i = 0; i < chunks.Count; i++)
        {
            var metadata = document.WithMetadata("chunk", i).WithMetadata("total_chunks", chunks.Count).Metadata;
            result.Add(new Document(chunks[i], metadata));
        }
        return result;
    }

    private static void Flush(StringBuilder current, List<string> chunks)
    {
        if (current.Length > 0)
        {
            chunks.Add(current.ToString());
            current.Clear();
        }
    }

    private IEnumerable<string> HardSplit(string text)
    {
        var step = ChunkSize - Overlap;
        for (var start = 0; start < text.Length; start += step)
        {
            var length = Math.Min(ChunkSize, text.Length - start);
            yield return text.Substring(start, length);
            if (start + length >= text.Length) break;
        }
    }
}

/// <summary>
/// Splits text recursively: tries the largest separator first (paragraphs),
/// then lines, sentences, words — the LangChain RecursiveCharacterTextSplitter strategy.
/// </summary>
public sealed class RecursiveCharacterTextSplitter : ITextSplitter
{
    private static readonly string[] DefaultSeparators = { "\n\n", "\n", ". ", " ", "" };

    private readonly string[] _separators;

    /// <summary>Creates a recursive splitter.</summary>
    public RecursiveCharacterTextSplitter(int chunkSize = 1000, int overlap = 0, string[]? separators = null)
    {
        if (chunkSize < 1) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        ChunkSize = chunkSize;
        Overlap = overlap;
        _separators = separators ?? DefaultSeparators;
    }

    /// <summary>Maximum chunk length.</summary>
    public int ChunkSize { get; }

    /// <summary>Characters of context repeated at the start of each hard-split chunk.</summary>
    public int Overlap { get; }

    /// <inheritdoc />
    public IReadOnlyList<Document> Split(Document document)
    {
        var chunks = SplitText(document.Text, 0);
        var result = new List<Document>(chunks.Count);
        for (var i = 0; i < chunks.Count; i++)
        {
            var metadata = document.WithMetadata("chunk", i).WithMetadata("total_chunks", chunks.Count).Metadata;
            result.Add(new Document(chunks[i], metadata));
        }
        return result;
    }

    private List<string> SplitText(string text, int separatorIndex)
    {
        var chunks = new List<string>();
        if (text.Length <= ChunkSize)
        {
            if (text.Trim().Length > 0) chunks.Add(text.Trim());
            return chunks;
        }

        var separator = separatorIndex < _separators.Length ? _separators[separatorIndex] : string.Empty;
        var units = separator.Length == 0
            ? new[] { text }
            : text.Split(new[] { separator }, StringSplitOptions.None);

        var current = new StringBuilder();
        foreach (var unit in units)
        {
            if (unit.Length > ChunkSize)
            {
                Flush(current, chunks);
                if (separatorIndex + 1 < _separators.Length)
                {
                    chunks.AddRange(SplitText(unit, separatorIndex + 1));
                }
                else
                {
                    var step = ChunkSize - Overlap;
                    for (var start = 0; start < unit.Length; start += step)
                    {
                        var length = Math.Min(ChunkSize, unit.Length - start);
                        chunks.Add(unit.Substring(start, length));
                        if (start + length >= unit.Length) break;
                    }
                }
                continue;
            }

            if (current.Length > 0 && current.Length + separator.Length + unit.Length > ChunkSize)
                Flush(current, chunks);

            if (current.Length > 0) current.Append(separator);
            current.Append(unit);
        }
        Flush(current, chunks);
        return chunks;
    }

    private static void Flush(StringBuilder current, List<string> chunks)
    {
        if (current.Length > 0)
        {
            chunks.Add(current.ToString());
            current.Clear();
        }
    }
}
