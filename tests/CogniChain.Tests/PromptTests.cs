using CogniChain.Core;
using Xunit;

namespace CogniChain.Tests;

public class PromptTests
{
    [Fact]
    public void PromptTemplate_formats_variables()
    {
        var template = PromptTemplate.Create("Hello {name}, welcome to {place}!");
        var result = template.Format(CogniChain.Core.Vars.Of(("name", "Ada"), ("place", "CogniChain")));
        Assert.Equal("Hello Ada, welcome to CogniChain!", result);
    }

    [Fact]
    public void PromptTemplate_lists_variables_in_order()
    {
        var template = PromptTemplate.Create("{a} then {b} then {a} again");
        Assert.Equal(new[] { "a", "b" }, template.Variables);
    }

    [Fact]
    public void PromptTemplate_escapes_braces()
    {
        var template = PromptTemplate.Create("JSON looks like {{\"key\": \"value\"}} for {user}");
        var result = template.Format(CogniChain.Core.Vars.Of(("user", "ada")));
        Assert.Equal("JSON looks like {\"key\": \"value\"} for ada", result);
    }

    [Fact]
    public void PromptTemplate_throws_on_missing_variable()
    {
        var template = PromptTemplate.Create("Hello {name}");
        Assert.Throws<TemplateFormatException>(() => template.Format(CogniChain.Core.Vars.Of()));
    }

    [Fact]
    public void PromptTemplate_throws_on_unclosed_brace()
    {
        Assert.Throws<TemplateFormatException>(() => PromptTemplate.Create("oops {name"));
    }

    [Fact]
    public void PromptTemplate_partial_binds_defaults()
    {
        var template = PromptTemplate.Create("{greeting} {name}").Partial(("greeting", "Hi"));
        var result = template.Format(CogniChain.Core.Vars.Of(("name", "Grace")));
        Assert.Equal("Hi Grace", result);
    }

    [Fact]
    public void PromptTemplate_is_runnable_over_vars()
    {
        var result = PromptTemplate.Create("x={x}").Invoke(CogniChain.Core.Vars.Of(("x", 42)));
        Assert.Equal("x=42", result);
    }

    [Fact]
    public void ChatPromptTemplate_renders_roles()
    {
        var prompt = ChatPromptTemplate.FromMessages(
            (ChatRole.System, "You are {role}."),
            (ChatRole.User, "Question about {topic}?"));

        var request = prompt.Invoke(CogniChain.Core.Vars.Of(("role", "a pirate"), ("topic", "math")));

        Assert.Equal(2, request.Messages.Count);
        Assert.Equal(ChatRole.System, request.Messages[0].Role);
        Assert.Equal("You are a pirate.", request.Messages[0].Content);
        Assert.Equal("Question about math?", request.Messages[1].Content);
    }

    [Fact]
    public void ChatPromptTemplate_partial_carries_over()
    {
        var prompt = new ChatPromptTemplate()
            .AddSystem("Language: {lang}")
            .AddUser("Translate: {text}")
            .Partial(("lang", "fr"));

        var request = prompt.Invoke(CogniChain.Core.Vars.Of(("text", "cat")));
        Assert.Equal("Language: fr", request.Messages[0].Content);
        Assert.Equal("Translate: cat", request.Messages[1].Content);
    }

    [Fact]
    public void FewShotChatPromptTemplate_renders_examples_then_question()
    {
        var examples = new List<IReadOnlyList<ChatMessage>>
        {
            new List<ChatMessage>
            {
                ChatMessage.User("Q: 2+2?"),
                ChatMessage.Assistant("A: 4"),
            },
        };
        var prompt = new FewShotChatPromptTemplate("Be terse.", examples, "Q: {question}?");

        var request = prompt.Invoke(CogniChain.Core.Vars.Of(("question", "3+3")));

        Assert.Equal(4, request.Messages.Count);
        Assert.Equal(ChatRole.System, request.Messages[0].Role);
        Assert.Equal("Q: 2+2?", request.Messages[1].Content);
        Assert.Equal("A: 4", request.Messages[2].Content);
        Assert.Equal("Q: 3+3?", request.Messages[3].Content);
    }
}
