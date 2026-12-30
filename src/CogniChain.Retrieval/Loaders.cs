using System.Text.RegularExpressions;

namespace CogniChain.Retrieval;

/// <summary>Loads documents into the indexing pipeline.</summary>
public interface IDocumentLoader
{
    /// <summary>Loads documents (callers should not assume an order).</summary>
    Task<IReadOnlyList<Document>> LoadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Turns in-memory strings into documents (handy for demos and tests).</summary>
public sealed class TextLoader : IDocumentLoader
{
    private readonly IReadOnlyList<(string Text, IReadOnlyDictionary<string, object?> Metadata)> _items;

    /// <summary>Creates a loader from texts with optional shared metadata.</summary>
    public TextLoader(IReadOnlyList<string> texts, IReadOnlyDictionary<string, object?>? sharedMetadata = null)
    {
        _items = texts.Select(t => (t, (IReadOnlyDictionary<string, object?>?)sharedMetadata ?? Empty())).ToList();
    }

    /// <summary>Creates a loader from (text, metadata) pairs.</summary>
    public TextLoader(IReadOnlyList<(string Text, IReadOnlyDictionary<string, object?> Metadata)> items) => _items = items;

    /// <inheritdoc />
    public Task<IReadOnlyList<Document>> LoadAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<Document>>(_items.Select(i => new Document(i.Text, i.Metadata)).ToList());

    private static IReadOnlyDictionary<string, object?> Empty() => new Dictionary<string, object?>();
}

/// <summary>Reads text/markdown files from a single path or a directory (with a glob).</summary>
public sealed class FileLoader : IDocumentLoader
{
    private readonly string _path;
    private readonly string _glob;

    /// <summary>Creates a loader; when <paramref name="path"/> is a directory, <paramref name="glob"/> selects files.</summary>
    public FileLoader(string path, string glob = "*.md")
    {
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _glob = glob;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Document>> LoadAsync(CancellationToken cancellationToken = default)
    {
        var files = Directory.Exists(_path)
            ? Directory.EnumerateFiles(_path, _glob, SearchOption.AllDirectories)
            : new[] { _path };

        var documents = new List<Document>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            documents.Add(new Document(
                File.ReadAllText(file),
                new Dictionary<string, object?>
                {
                    ["source"] = Path.GetFullPath(file),
                    ["title"] = Path.GetFileNameWithoutExtension(file),
                }));
        }
        return Task.FromResult<IReadOnlyList<Document>>(documents);
    }
}

/// <summary>Downloads a web page and strips it down to readable text (very light HTML handling).</summary>
public sealed class WebLoader : IDocumentLoader
{
    private readonly string _url;
    private readonly HttpClient _http;

    /// <summary>Creates a loader for one URL.</summary>
    /// <param name="url">The page to fetch.</param>
    /// <param name="httpClient">Optional preconfigured client (injected in tests).</param>
    public WebLoader(string url, HttpClient? httpClient = null)
    {
        _url = url ?? throw new ArgumentNullException(nameof(url));
        _http = httpClient ?? new HttpClient();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Document>> LoadAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(_url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync(cancellationToken);
        return new[] { new Document(StripHtml(html), new Dictionary<string, object?> { ["source"] = _url }) };
    }

    /// <summary>Removes scripts/styles/tags and collapses whitespace — good enough for RAG text.</summary>
    public static string StripHtml(string html)
    {
        var text = Regex.Replace(html, "<(script|style)[\\s\\S]*?</\\1>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, "\\s+", " ").Trim();
        return text;
    }
}
