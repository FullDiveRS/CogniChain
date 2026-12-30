using System.Text;
using CogniChain.Core;

namespace CogniChain.Retrieval;

/// <summary>A retrieval-augmented answer plus the documents it was grounded in.</summary>
public sealed record RagAnswer(string Answer, IReadOnlyList<Document> Sources);

/// <summary>
/// RetrievalQA chain: retrieve relevant documents for the question, stuff them
/// into the prompt, and ask the model to answer grounded in that context.
/// </summary>
public sealed class RetrievalQaChain : IRunnable<string, RagAnswer>
{
    private const string DefaultInstructions =
        "Answer the user's question using ONLY the numbered context passages below. "
        + "If the context does not contain the answer, say that you do not know. "
        + "When you use a passage, cite it as [n].";

    private readonly IChatModel _model;
    private readonly Retriever _retriever;
    private readonly string _instructions;

    /// <summary>Creates a RAG chain.</summary>
    public RetrievalQaChain(IChatModel model, Retriever retriever, string? instructions = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _retriever = retriever ?? throw new ArgumentNullException(nameof(retriever));
        _instructions = instructions ?? DefaultInstructions;
    }

    /// <summary>The retriever used by the chain.</summary>
    public Retriever Retriever => _retriever;

    /// <inheritdoc />
    public async Task<RagAnswer> InvokeAsync(
        string question, RunnableConfig? config = null, CancellationToken cancellationToken = default)
    {
        var hits = await _retriever.SearchAsync(question, cancellationToken);
        var context = BuildContext(hits);

        var request = new ChatRequest(new[]
        {
            ChatMessage.System(_instructions + "\n\nContext passages:\n" + context),
            ChatMessage.User(question),
        });
        var result = await _model.InvokeAsync(request, config, cancellationToken);
        return new RagAnswer(result.Text, hits.Select(h => h.Document).ToArray());
    }

    private static string BuildContext(IReadOnlyList<VectorHit> hits)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < hits.Count; i++)
        {
            var title = hits[i].Document.Metadata.TryGetValue("title", out var t) ? t?.ToString() : null;
            var source = hits[i].Document.Metadata.TryGetValue("source", out var s) ? s?.ToString() : null;
            var label = title ?? source ?? $"passage {i + 1}";
            sb.AppendLine($"[{i + 1}] ({label})");
            sb.AppendLine(hits[i].Document.Text.Trim());
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
