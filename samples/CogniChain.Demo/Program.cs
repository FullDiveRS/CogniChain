using CogniChain.Agents;
using CogniChain.Cognify;
using CogniChain.Core;
using CogniChain.Memory;
using CogniChain.Retrieval;

namespace CogniChain.Demo;

/// <summary>
/// A fully offline tour of CogniChain: every section uses deterministic mock
/// providers or the in-process Cognify brain — no API keys, no network.
/// </summary>
internal static class Program
{
    private static async Task Main()
    {
        Console.WriteLine("============================================================");
        Console.WriteLine(" CogniChain demo — LangChain-style agents in C#, fully offline");
        Console.WriteLine("============================================================");

        LcelChainDemo();
        StructuredOutputDemo();
        RagDemo();
        ReActAgentDemo();
        await StreamingDemo();
        MemoryDemo();
        MultiAgentDemo();
        CognifyBrainDemo();

        Console.WriteLine("\nAll demos completed.");
    }

    private static void LcelChainDemo()
    {
        Header("1. LCEL-style chain: prompt | model | parser");
        var model = MockChatModel.Scripted("Paris.");
        var prompt = ChatPromptTemplate.FromMessages(
            (ChatRole.System, "Answer with the city name only."),
            (ChatRole.User, "What is the capital of {country}?"));

        var chain = prompt.Pipe(model).Pipe(new TextOutputParser());
        var tracer = new InMemoryTracer();
        var config = RunnableConfig.Default.WithTracer(tracer);

        var answer = chain.Invoke(CogniChain.Core.Vars.Of(("country", "France")), config);
        Console.WriteLine($"answer  : {answer}");
        Console.WriteLine($"traced  : {tracer.Count} events ({string.Join(", ", tracer.Events.Select(e => e.Kind))})");
    }

    private static void StructuredOutputDemo()
    {
        Header("2. Structured output (JSON schema from a C# type)");
        var model = MockChatModel.Json(new CityInfo
        {
            Name = "Paris",
            Country = "France",
            PopulationMillions = 11,
        });

        var extract = model.WithStructuredOutput<CityInfo>();
        var city = extract.Invoke("Tell me about the capital of France.");
        Console.WriteLine($"name    : {city.Name}");
        Console.WriteLine($"country : {city.Country}");
        Console.WriteLine($"people  : ~{city.PopulationMillions}M");
    }

    private sealed class CityInfo
    {
        public string Name { get; set; } = "";
        public string Country { get; set; } = "";
        public int PopulationMillions { get; set; }
    }

    private static void RagDemo()
    {
        Header("3. RAG: index the docs/ folder, retrieve, answer with sources");
        var embedder = new MockEmbedder(dimensions: 256);
        var store = new InMemoryVectorStore();

        var dataDir = Path.Combine(AppContext.BaseDirectory, "Data");
        var docs = new FileLoader(dataDir, "*.md").LoadAsync().Result;
        var chunks = new RecursiveCharacterTextSplitter(chunkSize: 220).SplitAll(docs);
        var vectors = embedder.EmbedBatchAsync(chunks.Select(c => c.Text).ToArray()).Result;
        store.AddAsync(chunks, vectors).Wait();
        Console.WriteLine($"indexed : {docs.Count} documents -> {chunks.Count} chunks");

        var retriever = new Retriever(embedder, store, topK: 2);
        var model = MockChatModel.Create(request =>
        {
            var system = request.Messages.First(m => m.Role == ChatRole.System).Content;
            var passage = system.Split('\n').FirstOrDefault(l => l.StartsWith("[1]")) ?? "[1]";
            return $"Grounded answer from {passage.Trim()}";
        });
        var qa = new RetrievalQaChain(model, retriever);

        var answer = qa.Invoke("What is CogniChain and does it need API keys?");
        Console.WriteLine($"sources : {answer.Sources.Count} passages");
        Console.WriteLine($"answer  : {answer.Answer}");
    }

    private static void ReActAgentDemo()
    {
        Header("4. ReAct agent with tools (text protocol — works with ANY model)");
        var tools = new ITool[]
        {
            new LambdaTool("calculator", "Evaluates arithmetic like 12*12.",
                args => ToolOutput.Ok(MiniMath.Evaluate(args))),
            new LambdaTool("time", "Returns the current local time.",
                _ => ToolOutput.Ok(DateTime.Now.ToString("HH:mm:ss"))),
        };
        var model = MockChatModel.Scripted(
            "Thought: I need math.\nAction: calculator\nAction Input: {\"input\":\"12*12\"}",
            "Thought: done.\nFinal Answer: 12*12 is 144.");

        var executor = new AgentExecutor(new ReActAgent(model, tools), tools, maxIterations: 5);
        var result = executor.Invoke("What is 12*12?");

        Console.WriteLine($"steps   : {result.Steps.Count}");
        Console.WriteLine($"tool out: {result.Steps[0].Observations[0].Content}");
        Console.WriteLine($"answer  : {result.Output}");
    }

    private static class MiniMath
    {
        public static string Evaluate(string argsJson)
        {
            var expression = argsJson;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
                expression = doc.RootElement.GetProperty("input").GetString() ?? "";
            }
            catch { /* plain string */ }

            expression = expression.Replace(" ", "");
            var m = System.Text.RegularExpressions.Regex.Match(expression, @"^(\d+(?:\.\d+)?)([+\-*/x])(\d+(?:\.\d+)?)$");
            if (!m.Success) return "cannot evaluate";
            var a = double.Parse(m.Groups[1].Value);
            var b = double.Parse(m.Groups[3].Value);
            return m.Groups[2].Value switch
            {
                "+" => $"{a + b}",
                "-" => $"{a - b}",
                "*" or "x" => $"{a * b}",
                "/" => b == 0 ? "div by zero" : $"{a / b}",
                _ => "unsupported",
            };
        }
    }

    private static async Task StreamingDemo()
    {
        Header("5. Streaming: word-by-word deltas + final aggregate");
        var model = MockChatModel.Echo(prefix: "Sure! ");
        Console.Write("stream  : ");
        await foreach (var update in model.Stream(new ChatRequest(new[] { ChatMessage.User("tell me a secret") })))
        {
            if (update.TextDelta is { } delta) Console.Write(delta);
            if (update.Final is { } final) Console.WriteLine($"\nfinal   : {final.Text}");
        }
    }

    private static void MemoryDemo()
    {
        Header("6. Memory: the conversation stays coherent across turns");
        var model = MockChatModel.Create(request =>
        {
            var user = request.LastMessageOf(ChatRole.User)?.Content ?? "";
            var earlier = request.Messages
                .Where(m => m.Role == ChatRole.User && m.Content != user)
                .Select(m => m.Content).FirstOrDefault();
            return earlier is null ? "Nice to meet you!" : $"You told me earlier: \"{earlier}\"";
        });
        var chain = new ConversationChain(model, new ConversationBufferMemory());

        Console.WriteLine(chain.Invoke(CogniChain.Core.Vars.Of(("input", "My name is Ada and I study octopuses."))));
        Console.WriteLine(chain.Invoke(CogniChain.Core.Vars.Of(("input", "What am I studying?"))));
    }

    private static void MultiAgentDemo()
    {
        Header("7. Multi-agent: supervisor routes work to specialists");
        var router = MockChatModel.Scripted("NEXT: researcher", "FINISH: The report is ready.");
        var researcher = new AgentExecutor(
            new ReActAgent(MockChatModel.Scripted("Final Answer: gathered 3 sources about octopuses."),
                Array.Empty<ITool>()),
            name: "researcher");
        var writer = new AgentExecutor(
            new ReActAgent(MockChatModel.Scripted("Final Answer: wrote the draft."),
                Array.Empty<ITool>()),
            name: "writer");

        var team = new SupervisorTeam(router, new Dictionary<string, AgentExecutor>
        {
            ["researcher"] = researcher,
            ["writer"] = writer,
        });

        var answer = team.Invoke("Write a short report on octopuses.");
        Console.WriteLine($"answer  : {answer}");
    }

    private static void CognifyBrainDemo()
    {
        Header("8. The offline Cognify brain (deep integration)");
        using var brain = CognifyBrainBuilder.Create("Aria", "A curious, warm assistant.")
            .WithPersonality(openness: 0.9, extraversion: 0.7)
            .WithReasoning()
            .WithThinking()
            .WithMemory()
            .WithEmotions()
            .WithEmbeddings()
            .WithMultilingual()
            .WithSelfLearning()
            .WithToolModule()
            .WithGoal("learn", 0.8, "curiosity")
            .Build();

        Console.WriteLine($"model   : {brain.ChatModel.ModelName}");
        Console.WriteLine($"ask     : {brain.Ask("what is a bird?")}"); 
        brain.Teach("birds are animals");
        Console.WriteLine($"taught  : birds are animals");
        Console.WriteLine($"ask     : {brain.Ask("are birds animals?")}");
        brain.Reinforce(0.9);

        var result = brain.ChatModel.Invoke(new ChatRequest(new[] { ChatMessage.User("tell me about birds") }));
        if (result.Metadata.TryGetValue("cognify.chain_of_thought", out var chain) && chain is string[] steps)
        {
            Console.WriteLine($"thought : {steps.Length} chain-of-thought steps, e.g. \"{steps[0]}\"");
        }
        Console.WriteLine($"feeling : {brain.Mind.Feeling?.ToString() ?? "(none reported)"}");

        brain.Mind.AttachTools(new[]
        {
            new LambdaTool("shout", "Shouts the input back in upper case.",
                args => ToolOutput.Ok(ExtractInput(args).ToUpperInvariant())),
        });
        var toolResult = brain.Mind.Tools!.Invoke("shout",
            new Dictionary<string, string> { ["input"] = "cognify rocks" });
        Console.WriteLine($"tool    : shout -> {toolResult.Output}");
    }

    private static string ExtractInput(string argsJson)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            return doc.RootElement.GetProperty("input").GetString() ?? "";
        }
        catch { return argsJson; }
    }

    private static void Header(string title)
    {
        Console.WriteLine();
        Console.WriteLine("------------------------------------------------------------");
        Console.WriteLine($" {title}");
        Console.WriteLine("------------------------------------------------------------");
    }
}
