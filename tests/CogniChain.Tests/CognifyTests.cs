using CogniChain.Agents;
using CogniChain.Cognify;
using CogniChain.Core;
using CogniChain.Retrieval;
using Xunit;

namespace CogniChain.Tests;

/// <summary>
/// End-to-end tests of the Cognify offline brain integration. These run the
/// real Cognify Mind in-process — no network, no API keys.
/// </summary>
public class CognifyTests
{
    private static CognifyBrain BuildBrain()
    {
        return CognifyBrainBuilder.Create("Aria", "A helpful test brain.")
            .WithPersonality(openness: 0.9, extraversion: 0.7)
            .WithReasoning()
            .WithThinking()
            .WithMemory()
            .WithEmotions()
            .WithEmbeddings()
            .WithMultilingual()
            .WithToolModule()
            .WithGoal("learn", 0.8, "curiosity")
            .Build();
    }

    private static ITool UpperCase() => new LambdaTool(
        "upper-case",
        "Returns the given input in upper case.",
        args =>
        {
            using var doc = System.Text.Json.JsonDocument.Parse(args);
            var input = doc.RootElement.GetProperty("input").GetString() ?? "";
            return ToolOutput.Ok(input.ToUpperInvariant());
        });

    [Fact]
    public void Brain_builds_and_answers_offline()
    {
        using var brain = BuildBrain();
        var answer = brain.Ask("what is a bird?");
        Assert.False(string.IsNullOrWhiteSpace(answer));
        Assert.Equal("cognify:Aria", brain.ChatModel.ModelName);
    }

    [Fact]
    public void ChatModel_returns_metadata_and_chain_of_thought()
    {
        using var brain = BuildBrain();
        var result = brain.ChatModel.Invoke(
            new ChatRequest(new[] { ChatMessage.User("what is a bird?") }));

        Assert.False(string.IsNullOrWhiteSpace(result.Text));
        Assert.True(result.Metadata.ContainsKey("cognify.confidence"));
        Assert.True((double)result.Metadata["cognify.confidence"]! >= 0);
        Assert.True(result.Metadata.ContainsKey("cognify.chain_of_thought"));
        var steps = (string[])result.Metadata["cognify.chain_of_thought"]!;
        Assert.NotEmpty(steps);
    }

    [Fact]
    public async Task ChatModel_works_inside_an_LlmChain()
    {
        using var brain = BuildBrain();
        var prompt = ChatPromptTemplate.FromMessages(
            (ChatRole.System, "You are a knowledgeable assistant."),
            (ChatRole.User, "{question}"));
        var chain = LlmChain.Create(brain.ChatModel, prompt);

        var answer = await chain.InvokeAsync(CogniChain.Core.Vars.Of(("question", "what is a bird?")));
        Assert.False(string.IsNullOrWhiteSpace(answer));
    }

    [Fact]
    public void Teach_then_ask_still_responds()
    {
        using var brain = BuildBrain();
        var learned = brain.Teach("birds are animals");
        Assert.True(learned >= 0);

        var answer = brain.Ask("are birds animals?");
        Assert.False(string.IsNullOrWhiteSpace(answer));
    }

    [Fact]
    public void Embedder_provides_deterministic_vectors()
    {
        using var brain = BuildBrain();
        var embedder = new CognifyEmbedder(brain.Mind);

        Assert.True(embedder.Dimensions > 0);
        var a = embedder.EmbedAsync("the cat sat").Result;
        var b = embedder.EmbedAsync("the cat sat").Result;
        Assert.Equal(a, b);
        Assert.Equal(embedder.Dimensions, a.Length);
    }

    [Fact]
    public void VectorStore_indexes_and_searches()
    {
        using var brain = BuildBrain();
        var store = new CognifyVectorStore(brain.Mind);
        var embedder = new CognifyEmbedder(brain.Mind);

        var docs = new[]
        {
            new Document("the cat sat on the mat", new Dictionary<string, object?> { ["title"] = "cats" }),
            new Document("quarterly revenue report", new Dictionary<string, object?> { ["title"] = "finance" }),
        };
        var vectors = embedder.EmbedBatchAsync(docs.Select(d => d.Text).ToArray()).Result;
        store.AddAsync(docs, vectors).Wait();

        Assert.Equal(2, store.Count);
        var hits = store.SearchAsync(embedder.EmbedAsync("cat on mat").Result, topK: 2).Result;
        // The unrelated finance passage falls below the similarity floor —
        // only the truly relevant passage is returned.
        Assert.True(hits.Count >= 1);
        Assert.Contains("cat", hits[0].Document.Text);
        Assert.True(hits[0].Score >= hits[^1].Score);
    }

    [Fact]
    public void ToolBridge_registers_chain_tools_into_the_mind()
    {
        using var brain = BuildBrain();
        brain.Mind.AttachTools(new[] { UpperCase() });

        var registered = brain.Mind.Tools!.Registry.Get("upper-case");
        Assert.NotNull(registered);

        var result = brain.Mind.Tools!.Invoke("upper-case",
            new Dictionary<string, string> { ["input"] = "hello" });
        Assert.True(result.Success);
        Assert.Equal("HELLO", result.Output);
    }

    [Fact]
    public void ToolBridge_exposes_cognify_tools_to_agents()
    {
        using var brain = BuildBrain();
        var cognifyBuiltin = brain.Mind.Tools!.Registry.All().FirstOrDefault();
        if (cognifyBuiltin is null)
        {
            // No built-in tools available in this build — bridge a custom one instead.
            brain.Mind.AttachTools(new[] { UpperCase() });
            cognifyBuiltin = brain.Mind.Tools!.Registry.Get("upper-case")!;
        }

        var chainTool = CognifyToolBridge.AsChainTool(cognifyBuiltin);
        Assert.Equal(cognifyBuiltin.Name, chainTool.Name);
        Assert.Contains("properties", chainTool.ParametersJson);
    }

    [Fact]
    public void ChatMemory_mirrors_turns_into_the_mind()
    {
        using var brain = BuildBrain();
        var memory = new CognifyChatMemory(brain.Mind);

        memory.Append(ChatMessage.User("hello mind"));
        memory.Append(ChatMessage.Assistant("hello human"));

        Assert.Equal(2, memory.Load().Count);
        Assert.True(brain.Mind.Memory!.Counts.ShortTerm >= 2,
            $"expected mirrored memories, got {brain.Mind.Memory.Counts.ShortTerm}");
    }

    [Fact]
    public void Persistence_saves_mind_state_to_sqlite()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"cognichain-{Guid.NewGuid():N}.db");
        try
        {
            var builder = CognifyBrainBuilder.Create("Persisto", "A persistence test brain.")
                .WithReasoning()
                .WithMemory()
                .WithEmbeddings()
                .WithPersistence(dbPath);
            using var brain = builder.Build();

            brain.Ask("remember this moment");
            brain.SaveAsync().Wait();

            Assert.True(File.Exists(dbPath), "the SQLite mind file should exist");
            Assert.True(new FileInfo(dbPath).Length > 0);
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public void ReActAgent_runs_over_the_offline_brain()
    {
        using var brain = BuildBrain();
        brain.Mind.AttachTools(new[] { UpperCase() });

        // The offline brain may or may not follow the ReAct text protocol —
        // the executor must terminate with a usable answer either way.
        var executor = new AgentExecutor(
            new ReActAgent(brain.ChatModel, new[] { UpperCase() }),
            new[] { UpperCase() },
            maxIterations: 3);

        var result = executor.Invoke("please answer directly without tools: what is 1+1?");

        Assert.False(string.IsNullOrWhiteSpace(result.Output));
        Assert.True(result.HitMaxIterations || result.Steps.Count >= 1);
    }
}
