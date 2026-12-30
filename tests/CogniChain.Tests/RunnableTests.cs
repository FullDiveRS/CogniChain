using CogniChain.Core;
using Xunit;

namespace CogniChain.Tests;

public class RunnableTests
{
    [Fact]
    public void Pipe_composes_three_steps()
    {
        var chain = PromptTemplate.Create("Say {word}")
            .Pipe(text => text + "!")
            .Pipe(text => text.ToUpperInvariant());

        Assert.Equal("SAY HELLO!", chain.Invoke(CogniChain.Core.Vars.Of(("word", "hello"))));
    }

    [Fact]
    public async Task Pipe_composes_async_steps()
    {
        var chain = Runnable
            .Lambda<int, int>(async (x, ct) => await Task.FromResult(x + 1))
            .Pipe(x => x * 10);

        var result = await chain.InvokeAsync(3);
        Assert.Equal(40, result);
    }

    [Fact]
    public void Batch_runs_for_every_input()
    {
        var runnable = Runnable.Lambda<int, int>(x => x * 2);
        var results = runnable.Batch(new[] { 1, 2, 3 });
        Assert.Equal(new[] { 2, 4, 6 }, results);
    }

    [Fact]
    public void Parallel_collects_branch_outputs()
    {
        var parallel = Runnable.Parallel<string>(
            ("upper", Runnable.Lambda<string, object?>(s => s.ToUpperInvariant())),
            ("length", Runnable.Lambda<string, object?>(s => s.Length)));

        var result = parallel.Invoke("abc");
        Assert.Equal("ABC", result["upper"]);
        Assert.Equal(3, result["length"]);
    }

    [Fact]
    public void Router_picks_a_branch_at_runtime()
    {
        var router = Runnable.Router<int, string>(input =>
            input % 2 == 0
                ? Runnable.Lambda<int, string>(x => $"{x} is even")
                : Runnable.Lambda<int, string>(x => $"{x} is odd"));

        Assert.Equal("4 is even", router.Invoke(4));
        Assert.Equal("5 is odd", router.Invoke(5));
    }

    [Fact]
    public void RetryRunnable_retries_then_succeeds()
    {
        var attempts = 0;
        var flaky = Runnable.Lambda<int, string>(_ =>
        {
            attempts++;
            if (attempts < 3) throw new InvalidOperationException("flaky");
            return "recovered";
        });

        var result = flaky.WithRetry(maxAttempts: 5, delay: TimeSpan.Zero).Invoke(1);
        Assert.Equal("recovered", result);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public void RetryRunnable_gives_up_after_max_attempts()
    {
        var always = Runnable.Lambda<int, string>(_ => throw new InvalidOperationException("always fails"));
        Assert.Throws<InvalidOperationException>(
            () => always.WithRetry(maxAttempts: 2, delay: TimeSpan.Zero).Invoke(1));
    }

    [Fact]
    public void NamedRunnable_wraps_with_name()
    {
        var named = Runnable.Lambda<string, string>(s => s).WithName("shout");
        Assert.Equal("shout", named.Name);
    }

    [Fact]
    public void LlmChain_runs_prompt_model_parser()
    {
        var model = MockChatModel.Create(_ => "ALL CAPS REPLY");
        var prompt = ChatPromptTemplate.FromMessages(
            (ChatRole.System, "Shout everything."),
            (ChatRole.User, "{question}"));

        var chain = LlmChain.Create(model, prompt, new CogniChain.Core.TextOutputParser());
        var answer = chain.Invoke(CogniChain.Core.Vars.Of(("question", "why?")));

        Assert.Equal("ALL CAPS REPLY", answer);
    }

    [Fact]
    public async Task MockChatModel_streams_word_chunks_then_final()
    {
        var model = MockChatModel.Echo(prefix: "");
        var updates = new List<ChatUpdate>();
        await foreach (var update in model.Stream(
            new ChatRequest(new[] { ChatMessage.User("one two three") })))
        {
            updates.Add(update);
        }

        var deltas = updates.Where(u => !u.IsFinal).Select(u => u.TextDelta).ToList();
        Assert.Equal(3, deltas.Count);
        Assert.Equal("one ", deltas[0]);
        var final = updates.Last();
        Assert.True(final.IsFinal);
        Assert.Equal("one two three", final.Final!.Text);
    }

    [Fact]
    public void MockChatModel_scripted_throws_when_exhausted()
    {
        var model = MockChatModel.Scripted("only one reply");
        model.Invoke(new ChatRequest(new[] { ChatMessage.User("1") }));
        Assert.Throws<InvalidOperationException>(
            () => model.Invoke(new ChatRequest(new[] { ChatMessage.User("2") })));
    }

    [Fact]
    public void ChatModel_traces_llm_lifecycle()
    {
        var tracer = new InMemoryTracer();
        var model = MockChatModel.Echo();
        var config = RunnableConfig.Default.WithTracer(tracer);
        model.Invoke(new ChatRequest(new[] { ChatMessage.User("hi") }), config);

        var kinds = tracer.Events.Select(e => e.Kind).ToArray();
        Assert.Contains(TraceEventKind.LlmStart, kinds);
        Assert.Contains(TraceEventKind.LlmEnd, kinds);
    }

    [Fact]
    public void Sequence_traces_run_lifecycle()
    {
        var tracer = new InMemoryTracer();
        var chain = PromptTemplate.Create("{x}").Pipe(s => s.Length);
        chain.Invoke(CogniChain.Core.Vars.Of(("x", "abc")), RunnableConfig.Default.WithTracer(tracer));

        var kinds = tracer.Events.Select(e => e.Kind).ToArray();
        Assert.Contains(TraceEventKind.RunStart, kinds);
        Assert.Contains(TraceEventKind.RunEnd, kinds);
    }

    [Fact]
    public void JsonlTracer_writes_file_lines()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cognichain-trace-{Guid.NewGuid():N}.jsonl");
        try
        {
            var tracer = new JsonlTracer(path);
            tracer.Record(TraceEvent.Now(TraceEventKind.RunStart, "demo", "run1"));
            tracer.Record(TraceEvent.Now(TraceEventKind.RunEnd, "demo", "run1"));

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);
            Assert.Contains("\"RunStart\"", lines[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
