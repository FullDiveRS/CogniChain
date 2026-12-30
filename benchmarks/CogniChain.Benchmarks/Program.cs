using System.Diagnostics;
using System.Text.Json;
using CogniChain.Agents;
using CogniChain.Core;
using CogniChain.Retrieval;

namespace CogniChain.Benchmarks;

/// <summary>
/// Lightweight micro-benchmarks (warmup + repeated runs, median reported).
/// Fully offline: mock models and in-process stores only.
/// Results are printed as a table and written to artifacts/benchmark-results.json.
/// </summary>
internal static class Program
{
    private sealed record BenchResult(string Name, int Iterations, double MedianMs, double OpsPerSecond, double AvgUsPerOp);

    private static void Main()
    {
        Console.WriteLine("CogniChain micro-benchmarks (median of 3 runs, offline providers)");
        Console.WriteLine("==================================================================");

        var results = new List<BenchResult>
        {
            Run("prompt_template_format", 20_000, () =>
            {
                var template = PromptTemplate.Create("Hello {name}, welcome to {place}!");
                template.Format(CogniChain.Core.Vars.Of(("name", "Ada"), ("place", "CogniChain")));
            }),
            Run("lcel_chain_mock_model", 5_000, () =>
            {
                var model = MockChatModel.Echo();
                var prompt = ChatPromptTemplate.FromMessages(
                    (ChatRole.System, "Echo the input."),
                    (ChatRole.User, "{question}"));
                var chain = prompt.Pipe(model).Pipe(new TextOutputParser());
                chain.Invoke(CogniChain.Core.Vars.Of(("question", "benchmark")));
            }),
            Run("vector_search_2k_docs", 200, BuildVectorSearch()),
            Run("react_agent_two_steps", 300, BuildAgentRun()),
            Run("token_memory_append_load", 5_000, () =>
            {
                var memory = new CogniChain.Memory.TokenBufferMemory(maxTokens: 500);
                for (var i = 0; i < 20; i++) memory.Append(ChatMessage.User($"message number {i} with some content"));
                _ = memory.Load();
            }),
        };

        Console.WriteLine();
        Console.WriteLine($"{"benchmark",-28} {"iters",8} {"median",10} {"µs/op",10} {"ops/sec",12}");
        Console.WriteLine(new string('-', 72));
        foreach (var r in results)
        {
            Console.WriteLine($"{r.Name,-28} {r.Iterations,8} {r.MedianMs,10:F3} {r.AvgUsPerOp,10:F1} {r.OpsPerSecond,12:N0}");
        }

        var artifacts = Path.Combine(AppContext.BaseDirectory, "artifacts");
        Directory.CreateDirectory(artifacts);
        var path = Path.Combine(artifacts, "benchmark-results.json");
        File.WriteAllText(path, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"\nresults written to {path}");
    }

    private static Action BuildVectorSearch()
    {
        var embedder = new MockEmbedder(dimensions: 128);
        var store = new InMemoryVectorStore();
        var docs = new List<Document>();
        for (var i = 0; i < 2_000; i++)
        {
            docs.Add(new Document($"document {i} about topic {i % 37} with assorted filler text for realistic size"));
        }
        var vectors = embedder.EmbedBatchAsync(docs.Select(d => d.Text).ToArray()).Result;
        store.AddAsync(docs, vectors).Wait();
        var query = embedder.EmbedAsync("document 1234 about topic 12").Result;

        return () => { _ = store.SearchAsync(query, topK: 5).Result; };
    }

    private static Action BuildAgentRun()
    {
        var calculator = new LambdaTool("calculator", "Evaluates arithmetic.",
            args => ToolOutput.Ok("42"));

        // A fresh scripted model per run: MockChatModel scripts are single-use by design.
        return () =>
        {
            var model = MockChatModel.Scripted(
                "Thought: use the calculator.\nAction: calculator\nAction Input: {\"input\":\"6*7\"}",
                "Final Answer: 42.");
            var executor = new AgentExecutor(new ReActAgent(model, new[] { calculator }), new[] { calculator }, maxIterations: 4);
            executor.Invoke("what is 6*7?");
        };
    }

    private static BenchResult Run(string name, int iterations, Action action)
    {
        // Warmup
        for (var i = 0; i < Math.Max(1, iterations / 20); i++) action();

        var timings = new List<double>();
        for (var run = 0; run < 3; run++)
        {
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++) action();
            sw.Stop();
            timings.Add(sw.Elapsed.TotalMilliseconds);
        }
        timings.Sort();
        var medianMs = timings[timings.Count / 2];
        return new BenchResult(name, iterations, medianMs, iterations / medianMs * 1000, medianMs * 1000 / iterations);
    }
}
