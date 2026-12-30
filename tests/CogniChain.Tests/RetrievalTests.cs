using CogniChain.Core;
using CogniChain.Retrieval;
using Xunit;

namespace CogniChain.Tests;

public class RetrievalTests
{
    [Fact]
    public void CharacterTextSplitter_respects_chunk_size()
    {
        var splitter = new CharacterTextSplitter(chunkSize: 50, separator: "\n\n");
        var doc = new Document(string.Join("\n\n", Enumerable.Range(0, 10).Select(i => $"paragraph {i} with some text here")));

        var chunks = splitter.Split(doc);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Text.Length <= 50 + 12, $"chunk too long: {c.Text.Length}"));
        Assert.All(chunks, c => Assert.True(c.Metadata.ContainsKey("chunk")));
    }

    [Fact]
    public void RecursiveCharacterTextSplitter_hard_splits_long_unbroken_text()
    {
        var splitter = new RecursiveCharacterTextSplitter(chunkSize: 30, overlap: 5);
        var doc = new Document(new string('a', 100));

        var chunks = splitter.Split(doc);
        Assert.True(chunks.Count >= 3);
        Assert.All(chunks, c => Assert.True(c.Text.Length <= 30));
    }

    [Fact]
    public void Splitter_carries_metadata_into_chunks()
    {
        var splitter = new RecursiveCharacterTextSplitter(chunkSize: 40);
        var doc = new Document(string.Join(" ", Enumerable.Repeat("word", 30)),
            new Dictionary<string, object?> { ["source"] = "book" });

        var chunks = splitter.Split(doc);
        Assert.All(chunks, c => Assert.Equal("book", c.Metadata["source"]));
    }

    [Fact]
    public void MockEmbedder_is_deterministic_and_separates_topics()
    {
        var embedder = new MockEmbedder(dimensions: 128);
        var a1 = embedder.EmbedAsync("the cat sat on the mat").Result;
        var a2 = embedder.EmbedAsync("the cat sat on the mat").Result;
        var b = embedder.EmbedAsync("quarterly revenue projection spreadsheet").Result;

        Assert.Equal(VectorMath.CosineSimilarity(a1, a1), VectorMath.CosineSimilarity(a1, a2), 6);
        Assert.True(VectorMath.CosineSimilarity(a1, a2) > VectorMath.CosineSimilarity(a1, b),
            "identical texts must be more similar than unrelated texts");
    }

    [Fact]
    public void InMemoryVectorStore_ranks_by_similarity()
    {
        var embedder = new MockEmbedder(128);
        var store = new InMemoryVectorStore();
        var docs = new[]
        {
            new Document("the cat sat on the mat"),
            new Document("quarterly revenue projections for next fiscal year"),
            new Document("a dog chased the ball"),
        };
        var vectors = embedder.EmbedBatchAsync(docs.Select(d => d.Text).ToArray()).Result;
        store.AddAsync(docs, vectors).Wait();

        var hits = store.SearchAsync(embedder.EmbedAsync("cat on mat").Result, topK: 2).Result;

        Assert.Equal(2, hits.Count);
        Assert.Contains("cat", hits[0].Document.Text);
        Assert.True(hits[0].Score >= hits[1].Score);
    }

    [Fact]
    public void InMemoryVectorStore_applies_metadata_filter()
    {
        var embedder = new MockEmbedder(64);
        var store = new InMemoryVectorStore();
        var docs = new[]
        {
            new Document("alpha document", new Dictionary<string, object?> { ["tenant"] = "a" }),
            new Document("alpha document two", new Dictionary<string, object?> { ["tenant"] = "b" }),
        };
        var vectors = embedder.EmbedBatchAsync(docs.Select(d => d.Text).ToArray()).Result;
        store.AddAsync(docs, vectors).Wait();

        var hits = store.SearchAsync(
            embedder.EmbedAsync("alpha document").Result,
            topK: 5,
            filter: VectorFilter.Of(("tenant", "b"))).Result;

        Assert.Single(hits);
        Assert.Equal("b", hits[0].Document.Metadata["tenant"]);
    }

    [Fact]
    public void Retriever_returns_documents()
    {
        var embedder = new MockEmbedder(64);
        var store = new InMemoryVectorStore();
        var docs = new[] { new Document("cats are mammals"), new Document("stock market data") };
        store.AddAsync(docs, embedder.EmbedBatchAsync(docs.Select(d => d.Text).ToArray()).Result).Wait();

        var retriever = new Retriever(embedder, store, topK: 1);
        var results = retriever.Invoke("cats");

        Assert.Single(results);
        Assert.Contains("cats", results[0].Text);
    }

    [Fact]
    public void RetrievalQaChain_answers_with_sources()
    {
        var embedder = new MockEmbedder(64);
        var store = new InMemoryVectorStore();
        var docs = new[]
        {
            new Document("CogniChain is an agent framework.", new Dictionary<string, object?> { ["title"] = "intro" }),
            new Document("Unrelated filler text about weather."),
        };
        store.AddAsync(docs, embedder.EmbedBatchAsync(docs.Select(d => d.Text).ToArray()).Result).Wait();

        var model = MockChatModel.Create(request =>
        {
            var system = request.Messages.First(m => m.Role == ChatRole.System).Content;
            return system.Contains("[1]") ? "Grounded answer citing [1]." : "No context found.";
        });
        var retriever = new Retriever(embedder, store, topK: 2);
        var chain = new RetrievalQaChain(model, retriever);

        var answer = chain.Invoke("What is CogniChain?");

        Assert.Equal("Grounded answer citing [1].", answer.Answer);
        Assert.Equal(2, answer.Sources.Count);
    }

    [Fact]
    public async Task VectorChatMemory_recalls_relevant_history()
    {
        var embedder = new MockEmbedder(64);
        var memory = new VectorChatMemory(embedder, new InMemoryVectorStore(), relevantCount: 1, recentCount: 1);

        memory.Append(ChatMessage.User("I love quantum physics discussions"));
        memory.Append(ChatMessage.Assistant("Quantum physics is fascinating."));
        memory.Append(ChatMessage.User("Let's talk cooking now"));
        memory.Append(ChatMessage.Assistant("Cooking it is."));

        var recalled = await memory.LoadIntoAsync("tell me about quantum physics");

        // recent (1) + at most one older relevant turn, and quantum content present
        Assert.True(recalled.Count >= 2);
        Assert.Contains(recalled, m => m.Content.Contains("quantum", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void FileLoader_reads_files_with_metadata()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"cognichain-docs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.md"), "alpha file content");
            File.WriteAllText(Path.Combine(dir, "b.md"), "beta file content");

            var documents = new FileLoader(dir, "*.md").LoadAsync().Result;

            Assert.Equal(2, documents.Count);
            Assert.All(documents, d => Assert.True(d.Metadata.ContainsKey("source")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
