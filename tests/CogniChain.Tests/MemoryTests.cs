using CogniChain.Core;
using CogniChain.Memory;
using Xunit;

namespace CogniChain.Tests;

public class MemoryTests
{
    [Fact]
    public void BufferMemory_keeps_everything_in_order()
    {
        var memory = new ConversationBufferMemory();
        memory.Append(ChatMessage.User("hi"));
        memory.Append(ChatMessage.Assistant("hello"));

        var loaded = memory.Load();
        Assert.Equal(2, loaded.Count);
        Assert.Equal(ChatRole.User, loaded[0].Role);
        Assert.Equal("hello", loaded[1].Content);
    }

    [Fact]
    public void WindowMemory_keeps_only_recent_turns()
    {
        var memory = new ConversationWindowMemory(keepLast: 2);
        for (var i = 0; i < 5; i++) memory.Append(ChatMessage.User($"m{i}"));

        var loaded = memory.Load();
        Assert.Equal(new[] { "m3", "m4" }, loaded.Select(m => m.Content));
    }

    [Fact]
    public void TokenBufferMemory_respects_budget()
    {
        // ~4 chars per token; 40-char messages ≈ 10 tokens.
        var memory = new TokenBufferMemory(maxTokens: 25);
        for (var i = 0; i < 6; i++)
        {
            memory.Append(ChatMessage.User(new string('x', 40) + $" #{i}"));
        }

        var loaded = memory.Load();
        Assert.True(loaded.Count < 6, $"expected truncation, got {loaded.Count}");
        Assert.EndsWith("#5", loaded[^1].Content);
    }

    [Fact]
    public void SummaryMemory_distills_old_turns()
    {
        var model = MockChatModel.Create(_ => "The user greeted the assistant and discussed fruit.");
        var memory = new SummaryChatMemory(model, thresholdTurns: 4);
        memory.Append(ChatMessage.User("hello"));
        memory.Append(ChatMessage.Assistant("hi there"));
        memory.Append(ChatMessage.User("what is a plum?"));
        memory.Append(ChatMessage.Assistant("a fruit"));

        var loaded = memory.Load();

        var summary = loaded.FirstOrDefault(m => m.Role == ChatRole.System);
        Assert.NotNull(summary);
        Assert.Contains("fruit", summary!.Content);
        Assert.Equal(2, loaded.Count - 1); // remaining raw turns
    }

    [Fact]
    public void SummaryMemory_clear_resets()
    {
        var memory = new SummaryChatMemory(MockChatModel.Echo(), thresholdTurns: 4);
        memory.Append(ChatMessage.User("a"));
        memory.Clear();
        Assert.Empty(memory.Load());
        Assert.Equal(string.Empty, memory.CurrentSummary);
    }

    [Fact]
    public void ConversationChain_remembered_across_turns()
    {
        var model = MockChatModel.Create(request =>
        {
            var user = request.LastMessageOf(ChatRole.User)?.Content ?? "";
            var history = request.Messages.Where(m => m.Role == ChatRole.User && m.Content != user).ToList();
            return history.Count == 0 ? "First turn" : $"You earlier said: {history[0].Content}";
        });
        var memory = new ConversationBufferMemory();
        var chain = new ConversationChain(model, memory);

        var first = chain.Invoke(CogniChain.Core.Vars.Of(("input", "my name is Ada")));
        Assert.Equal("First turn", first);

        var second = chain.Invoke(CogniChain.Core.Vars.Of(("input", "who am I?")));
        Assert.Contains("my name is Ada", second);
    }

    [Fact]
    public void ConversationChain_requires_input_key()
    {
        var chain = new ConversationChain(MockChatModel.Echo(), new ConversationBufferMemory());
        Assert.Throws<TemplateFormatException>(() => chain.Invoke(CogniChain.Core.Vars.Of(("other", "x"))));
    }
}
