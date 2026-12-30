using System.Text.Json;
using CogniChain.Agents;
using CogniChain.Core;
using CogniChain.Memory;
using Xunit;

namespace CogniChain.Tests;

public class AgentTests
{
    private static ITool Calculator() => new LambdaTool(
        "calculator",
        "Evaluates a simple arithmetic expression like 2+2*3.",
        args => MiniMath.Evaluate(args));

    [Fact]
    public void ReActParser_parses_action_then_input()
    {
        var decision = ReActParser.Parse(
            "Thought: I need math.\nAction: calculator\nAction Input: {\"input\":\"2+2\"}\nObservation: 4");

        var action = Assert.IsType<AgentAction>(decision);
        Assert.Single(action.Calls);
        Assert.Equal("calculator", action.Calls[0].Name);
        Assert.Contains("2+2", action.Calls[0].ArgumentsJson);
    }

    [Fact]
    public void ReActParser_parses_final_answer()
    {
        var decision = ReActParser.Parse("Thought: done.\nFinal Answer: The answer is 4.");
        var finish = Assert.IsType<AgentFinish>(decision);
        Assert.Equal("The answer is 4.", finish.Output);
    }

    [Fact]
    public void ReActParser_wraps_plain_string_arguments()
    {
        var decision = ReActParser.Parse("Action: echo\nAction Input: hello world");
        var action = Assert.IsType<AgentAction>(decision);
        Assert.Contains("hello world", action.Calls[0].ArgumentsJson);
    }

    [Fact]
    public void ReActParser_falls_back_to_final_answer()
    {
        var decision = ReActParser.Parse("I'm just going to answer plainly.");
        var finish = Assert.IsType<AgentFinish>(decision);
        Assert.Contains("answer plainly", finish.Output);
    }

    [Fact]
    public void ReActAgent_executes_tool_then_finishes()
    {
        var model = MockChatModel.Scripted(
            "Thought: I need the calculator.\nAction: calculator\nAction Input: {\"input\":\"2+2\"}",
            "Thought: I have the answer.\nFinal Answer: The result is 4.");

        var executor = new AgentExecutor(
            new ReActAgent(model, new[] { Calculator() }),
            new[] { Calculator() },
            maxIterations: 5);

        var result = executor.Invoke("what is 2+2?");

        Assert.False(result.HitMaxIterations);
        Assert.Equal("The result is 4.", result.Output);
        Assert.Equal(2, result.Steps.Count);
        Assert.Equal("4", result.Steps[0].Observations[0].Content);
    }

    [Fact]
    public void AgentExecutor_reports_unknown_tool_and_recovers()
    {
        var model = MockChatModel.Scripted(
            "Thought: pick a tool.\nAction: does-not-exist\nAction Input: {}",
            "Final Answer: recovered after error.");

        var executor = new AgentExecutor(
            new ReActAgent(model, new[] { Calculator() }),
            new[] { Calculator() },
            maxIterations: 5);

        var result = executor.Invoke("do something");

        Assert.Equal("recovered after error.", result.Output);
        Assert.True(result.Steps[0].Observations[0].IsError);
        Assert.Contains("Unknown tool", result.Steps[0].Observations[0].Content);
    }

    [Fact]
    public void AgentExecutor_stops_at_max_iterations()
    {
        var actionText = "Thought: more.\nAction: calculator\nAction Input: {\"input\":\"1+1\"}";
        var model = MockChatModel.Create(_ => actionText);
        var executor = new AgentExecutor(
            new ReActAgent(model, new[] { Calculator() }),
            new[] { Calculator() },
            maxIterations: 3);

        var result = executor.Invoke("loop forever");

        Assert.True(result.HitMaxIterations);
        Assert.Equal(3, result.Steps.Count);
    }

    [Fact]
    public void AgentExecutor_feeds_memory()
    {
        var model = MockChatModel.Scripted("Final Answer: saved.");
        var memory = new ConversationBufferMemory();
        var executor = new AgentExecutor(
            new ReActAgent(model, Array.Empty<ITool>()), Array.Empty<ITool>(), memory);

        executor.Invoke("remember me");

        var loaded = memory.Load();
        Assert.Equal(2, loaded.Count);
        Assert.Equal("remember me", loaded[0].Content);
        Assert.Equal("saved.", loaded[1].Content);
    }

    [Fact]
    public void ToolCallingAgent_uses_native_tool_calls()
    {
        var model = MockChatModel.ScriptedResults(
            new ChatResult(ChatMessage.AssistantWithToolCalls(
                new[] { new ToolCall("call-1", "weather", "{\"city\":\"Paris\"}") })),
            new ChatResult(ChatMessage.Assistant("It is sunny in Paris.")));

        var weather = new LambdaTool("weather", "Current weather for a city.",
            args =>
            {
                var city = JsonDocument.Parse(args).RootElement.GetProperty("city").GetString();
                return ToolOutput.Ok($"Sunny, 24C in {city}");
            });

        var executor = new AgentExecutor(
            new ToolCallingAgent(model, new[] { weather }),
            new[] { weather });

        var result = executor.Invoke("weather in Paris?");

        Assert.Equal("It is sunny in Paris.", result.Output);
        Assert.Equal("Sunny, 24C in Paris", result.Steps[0].Observations[0].Content);
    }

    [Fact]
    public void ToolFactory_builds_tools_from_annotated_methods()
    {
        var registry = new ToolRegistry();
        registry.RegisterAll(ToolFactory.FromObject(new MySkills()));

        var tool = registry.Get("greet");
        Assert.NotNull(tool);

        var output = tool!.RunAsync("{\"name\":\"Ada\",\"times\":2}", new ToolContext("")).Result;
        Assert.False(output.IsError);
        Assert.Equal("Hi Ada! Hi Ada!", output.Content);
    }

    [Fact]
    public void ToolFactory_reports_missing_required_arguments()
    {
        var tool = ToolFactory.FromObject(new MySkills()).First(t => t.Name == "greet");
        var output = tool.RunAsync("{}", new ToolContext("")).Result;
        Assert.True(output.IsError);
        Assert.Contains("name", output.Content);
    }

    [Fact]
    public void LambdaTool_wraps_exceptions_as_failures()
    {
        var tool = new LambdaTool("boom", "always throws",
            (Func<string, ToolOutput>)(_ => throw new InvalidOperationException("kaboom")));
        var output = tool.RunAsync("{}", new ToolContext("")).Result;
        Assert.True(output.IsError);
        Assert.Contains("kaboom", output.Content);
    }

    [Fact]
    public void AgentAsTool_delegates_to_inner_agent()
    {
        var model = MockChatModel.Scripted("Final Answer: specialist result.");
        var inner = new AgentExecutor(new ReActAgent(model, Array.Empty<ITool>()), Array.Empty<ITool>(), name: "researcher");
        var tool = new AgentAsTool(inner);

        var output = tool.RunAsync("{\"input\":\"find stuff\"}", new ToolContext("")).Result;

        Assert.Equal("specialist result.", output.Content);
    }

    [Fact]
    public void AgentPipeline_chains_outputs()
    {
        var first = new AgentExecutor(
            new ReActAgent(MockChatModel.Scripted("Final Answer: step one."), Array.Empty<ITool>()),
            name: "first");
        var second = new AgentExecutor(
            new ReActAgent(MockChatModel.Scripted("Final Answer: step one then two."), Array.Empty<ITool>()),
            name: "second");

        var pipeline = new AgentPipeline(first, second);
        var final = pipeline.Invoke("go");

        Assert.Equal("step one then two.", final);
    }

    [Fact]
    public void SupervisorTeam_routes_and_finishes()
    {
        var router = MockChatModel.Scripted("NEXT: researcher", "FINISH: research complete.");
        var researcher = new AgentExecutor(
            new ReActAgent(MockChatModel.Scripted("Final Answer: notes gathered."), Array.Empty<ITool>()),
            name: "researcher");

        var team = new SupervisorTeam(router, new Dictionary<string, AgentExecutor> { ["researcher"] = researcher });

        var answer = team.Invoke("write a report");

        Assert.Equal("research complete.", answer);
    }

    [Fact]
    public void SupervisorTeam_falls_back_when_model_does_not_follow_protocol()
    {
        var router = MockChatModel.Create(_ => "I will just answer directly.");
        var team = new SupervisorTeam(router, new Dictionary<string, AgentExecutor>());

        var answer = team.Invoke("anything");
        Assert.Contains("answer directly", answer);
    }

    private sealed class MySkills
    {
        [ToolMethod("greet", "Greets someone N times.")]
        public string Greet(string name, int times = 1) =>
            string.Join(" ", Enumerable.Range(0, times).Select(_ => $"Hi {name}!"));
    }

    private static class MiniMath
    {
        public static ToolOutput Evaluate(string argumentsJson)
        {
            var expression = argumentsJson.Trim();
            try
            {
                expression = JsonDocument.Parse(argumentsJson).RootElement.GetProperty("input").GetString() ?? "";
            }
            catch
            {
                // plain-string argument: treat it as the expression
            }

            expression = expression.Replace(" ", string.Empty);
            var match = System.Text.RegularExpressions.Regex.Match(
                expression, @"^(\d+(?:\.\d+)?)([+\-*/x])(\d+(?:\.\d+)?)$");
            if (!match.Success)
                return ToolOutput.Fail($"Cannot evaluate '{expression}'. Expected: <number> <op> <number>.");
            var a = double.Parse(match.Groups[1].Value);
            var b = double.Parse(match.Groups[3].Value);
            return match.Groups[2].Value switch
            {
                "+" => ToolOutput.Ok($"{a + b}"),
                "-" => ToolOutput.Ok($"{a - b}"),
                "*" or "x" => ToolOutput.Ok($"{a * b}"),
                "/" when b != 0 => ToolOutput.Ok($"{a / b}"),
                _ => ToolOutput.Fail($"Unsupported operator '{match.Groups[2].Value}'."),
            };
        }
    }
}
