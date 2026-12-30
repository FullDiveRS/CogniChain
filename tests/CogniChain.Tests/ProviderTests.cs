using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CogniChain.Core;
using CogniChain.Providers.Anthropic;
using CogniChain.Providers.AzureOpenAI;
using CogniChain.Providers.OpenAI;
using Xunit;

namespace CogniChain.Tests;

public class ProviderTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        private readonly Func<HttpRequestMessage, string?, HttpResponseMessage> _responder;

        public FakeHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : request.Content.ReadAsStringAsync(cancellationToken).Result;
            return Task.FromResult(_responder(request, LastBody));
        }

        public static HttpResponseMessage Json(object payload, int status = 200)
            => new((HttpStatusCode)status) { Content = new StringContent(JsonSerializer(payload), Encoding.UTF8, "application/json") };

        public static HttpResponseMessage Sse(params string[] dataLines)
        {
            var sb = new StringBuilder();
            foreach (var line in dataLines)
            {
                sb.Append("data: ").AppendLine(line);
                sb.AppendLine();
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(sb.ToString(), Encoding.UTF8, "text/event-stream"),
            };
        }

        private static string JsonSerializer(object payload) => System.Text.Json.JsonSerializer.Serialize(payload);
    }

    // ---------------- OpenAI ----------------

    [Fact]
    public async Task OpenAIChatModel_sends_and_parses_chat_completions()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json(new
        {
            choices = new[]
            {
                new
                {
                    index = 0,
                    finish_reason = "stop",
                    message = new { role = "assistant", content = "Hello from GPT" },
                },
            },
            usage = new { prompt_tokens = 12, completion_tokens = 5 },
        }));
        var model = new OpenAIChatModel("sk-test", "gpt-4o-mini", httpHandler: handler);

        var result = await model.InvokeAsync(new ChatRequest(new[]
        {
            ChatMessage.System("be nice"),
            ChatMessage.User("hi"),
        }));

        Assert.Equal("Hello from GPT", result.Text);
        Assert.Equal(12, result.Usage!.InputTokens);
        Assert.Equal("stop", result.FinishReason);
        Assert.NotNull(handler.LastRequest);
        Assert.Contains("chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Contains("gpt-4o-mini", handler.LastBody);
        Assert.Contains("\"system\"", handler.LastBody);
    }

    [Fact]
    public async Task OpenAIChatModel_serializes_tool_definitions()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json(new
        {
            choices = new[] { new { finish_reason = "stop", message = new { content = "ok" } } },
        }));
        var model = new OpenAIChatModel("sk-test", httpHandler: handler);
        var options = new ChatOptions
        {
            Tools = new[] { new ToolDefinition("get_weather", "Gets weather", "{\"type\":\"object\"}") },
            Temperature = 0.2,
            MaxOutputTokens = 128,
        };

        await model.InvokeAsync(new ChatRequest(new[] { ChatMessage.User("weather?") }, options));

        Assert.Contains("\"tools\"", handler.LastBody);
        Assert.Contains("get_weather", handler.LastBody);
        Assert.Contains("\"temperature\"", handler.LastBody);
        Assert.Contains("\"max_tokens\"", handler.LastBody);
    }

    [Fact]
    public async Task OpenAIChatModel_parses_tool_calls_from_response()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json(new
        {
            choices = new[]
            {
                new
                {
                    finish_reason = "tool_calls",
                    message = new
                    {
                        role = "assistant",
                        content = "",
                        tool_calls = new[] { new { id = "c1", type = "function", function = new { name = "calc", arguments = "{\"x\":1}" } } },
                    },
                },
            },
        }));
        var model = new OpenAIChatModel("sk-test", httpHandler: handler);

        var result = await model.InvokeAsync(new ChatRequest(new[] { ChatMessage.User("calc") }));

        Assert.Equal("tool_calls", result.FinishReason);
        Assert.NotNull(result.Message.ToolCalls);
        Assert.Equal("calc", result.Message.ToolCalls![0].Name);
        Assert.Equal("{\"x\":1}", result.Message.ToolCalls[0].ArgumentsJson);
    }

    [Fact]
    public async Task OpenAIChatModel_streams_sse_deltas()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Sse(
            "{\"choices\":[{\"delta\":{\"content\":\"Hel\"}}]}",
            "{\"choices\":[{\"delta\":{\"content\":\"lo\"}}]}",
            "{\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}",
            "[DONE]"));
        var model = new OpenAIChatModel("sk-test", httpHandler: handler);

        var updates = new List<ChatUpdate>();
        await foreach (var update in model.Stream(new ChatRequest(new[] { ChatMessage.User("hi") })))
        {
            updates.Add(update);
        }

        var deltas = updates.Where(u => !u.IsFinal).Select(u => u.TextDelta).ToList();
        Assert.Equal(new[] { "Hel", "lo" }, deltas);
        Assert.Equal("Hello", updates.Last().Final!.Text);
        Assert.Equal("stop", updates.Last().Final!.FinishReason);
    }

    [Fact]
    public async Task OpenAIChatModel_throws_clear_error_on_failure()
    {
        var handler = new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"error\":\"bad key\"}") });
        var model = new OpenAIChatModel("sk-bad", httpHandler: handler);

        var exception = await Assert.ThrowsAsync<CogniChainException>(
            () => model.InvokeAsync(new ChatRequest(new[] { ChatMessage.User("hi") })));
        Assert.Contains("401", exception.Message);
    }

    [Fact]
    public async Task OpenAIEmbedder_embeds_via_api()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json(new
        {
            data = new[]
            {
                new { index = 0, embedding = new[] { 0.5, 0.5, 0.0 } },
                new { index = 1, embedding = new[] { 0.0, 1.0, 0.0 } },
            },
        }));
        var embedder = new OpenAIEmbedder("sk-test", dimensions: 3, httpHandler: handler);

        var vectors = await embedder.EmbedBatchAsync(new[] { "a", "b" });

        Assert.Equal(3, embedder.Dimensions);
        Assert.Equal(2, vectors.Count);
        Assert.Equal(0.5f, vectors[0][0]);
    }

    // ---------------- Azure OpenAI ----------------

    [Fact]
    public async Task AzureOpenAIChatModel_uses_deployment_url_and_api_key()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json(new
        {
            choices = new[] { new { finish_reason = "stop", message = new { content = "azure says hi" } } },
        }));
        var model = new AzureOpenAIChatModel(
            "https://my-resource.openai.azure.com", "gpt-deploy", "az-key", httpHandler: handler);

        var result = await model.InvokeAsync(new ChatRequest(new[] { ChatMessage.User("hi") }));

        Assert.Equal("azure says hi", result.Text);
        Assert.Contains("/openai/deployments/gpt-deploy/chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Contains("api-version=2024-10-21", handler.LastRequest.RequestUri.ToString());
        Assert.True(handler.LastRequest.Headers.Contains("api-key"));
        Assert.Equal("azure:gpt-deploy", model.ModelName);
    }

    // ---------------- Anthropic ----------------

    [Fact]
    public async Task AnthropicChatModel_uses_messages_api_with_headers()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json(new
        {
            content = new object[] { new { type = "text", text = "Hello from Claude" } },
            stop_reason = "end_turn",
            usage = new { input_tokens = 9, output_tokens = 4 },
        }));
        var model = new AnthropicChatModel("sk-ant-test", "claude-3-5-sonnet-latest", httpHandler: handler);

        var result = await model.InvokeAsync(new ChatRequest(new[]
        {
            ChatMessage.System("be nice"),
            ChatMessage.User("hi"),
        }));

        Assert.Equal("Hello from Claude", result.Text);
        Assert.Equal(9, result.Usage!.InputTokens);
        Assert.Equal("stop", result.FinishReason);
        Assert.Contains("v1/messages", handler.LastRequest!.RequestUri!.ToString());
        Assert.True(handler.LastRequest.Headers.Contains("x-api-key"));
        Assert.True(handler.LastRequest.Headers.Contains("anthropic-version"));
        Assert.Contains("\"system\"", handler.LastBody);
        Assert.DoesNotContain("\"role\":\"system\"", handler.LastBody);
    }

    [Fact]
    public void Anthropic_maps_tool_flow_into_blocks()
    {
        var turns = AnthropicChatModel.BuildConversationBlocks(new[]
        {
            ChatMessage.System("be nice"),
            ChatMessage.User("what is the weather?"),
            ChatMessage.AssistantWithToolCalls(new[] { new ToolCall("t1", "weather", "{\"city\":\"Paris\"}") }),
            ChatMessage.Tool("Sunny 24C", "t1", "weather"),
        });

        Assert.Equal(3, turns.Count); // system excluded; user; assistant; user(tool_result)
        Assert.Equal("user", turns[0].Role);
        Assert.Equal("assistant", turns[1].Role);
        Assert.Equal("user", turns[2].Role);
        var blocks = turns[2].Blocks;
        Assert.Contains("tool_result", blocks.ToJsonString());
        Assert.Contains("t1", blocks.ToJsonString());
    }

    [Fact]
    public void Anthropic_maps_stop_reasons()
    {
        Assert.Equal("tool_calls", AnthropicChatModel.MapStopReason("tool_use"));
        Assert.Equal("stop", AnthropicChatModel.MapStopReason("end_turn"));
        Assert.Equal("max_tokens", AnthropicChatModel.MapStopReason("max_tokens"));
    }

    [Fact]
    public async Task AnthropicChatModel_streams_sse_events()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Sse(
            "{\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":7}}}",
            "{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Hi\"}}",
            "{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\" there\"}}",
            "{\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":3}}",
            "{\"type\":\"message_stop\"}"));
        var model = new AnthropicChatModel("sk-ant-test", httpHandler: handler);

        var updates = new List<ChatUpdate>();
        await foreach (var update in model.Stream(new ChatRequest(new[] { ChatMessage.User("hi") })))
        {
            updates.Add(update);
        }

        var deltas = updates.Where(u => !u.IsFinal).Select(u => u.TextDelta).ToList();
        Assert.Equal(new[] { "Hi", " there" }, deltas);
        var final = updates.Last().Final!;
        Assert.Equal("Hi there", final.Text);
        Assert.Equal(7, final.Usage!.InputTokens);
        Assert.Equal(3, final.Usage.OutputTokens);
    }
}
