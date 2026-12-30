using CogniChain.Core;
using Xunit;

namespace CogniChain.Tests;

public class ParserTests
{
    private static ChatResult Result(string text) => new(ChatMessage.Assistant(text));

    [Fact]
    public void TextOutputParser_returns_raw_text()
    {
        var parsed = new TextOutputParser().Invoke(Result("  hello world "));
        Assert.Equal("  hello world ", parsed);
    }

    [Fact]
    public void CommaSeparatedListOutputParser_splits_and_trims()
    {
        var parsed = new CommaSeparatedListOutputParser().Invoke(Result("apples, pears , , plums"));
        Assert.Equal(new[] { "apples", "pears", "plums" }, parsed);
    }

    [Fact]
    public void NumberedListOutputParser_strips_numbers()
    {
        var parsed = new NumberedListOutputParser().Invoke(Result("1. apples\n2) pears\n3.  plums"));
        Assert.Equal(new[] { "apples", "pears", "plums" }, parsed);
    }

    [Fact]
    public void JsonExtractor_finds_plain_json()
    {
        var extracted = JsonExtractor.Extract("The answer is {\"a\": 1} as requested");
        Assert.Equal("{\"a\": 1}", extracted);
    }

    [Fact]
    public void JsonExtractor_finds_fenced_json()
    {
        var extracted = JsonExtractor.Extract("Here you go:\n```json\n{\"a\": {\"b\": [1, 2]}}\n```\nEnjoy!");
        Assert.Equal("{\"a\": {\"b\": [1, 2]}}", extracted);
    }

    [Fact]
    public void JsonExtractor_ignores_braces_inside_strings()
    {
        var extracted = JsonExtractor.Extract("{\"text\": \"not } a brace\"}");
        Assert.NotNull(extracted);
        Assert.Contains("not } a brace", extracted);
    }

    [Fact]
    public void JsonExtractor_returns_null_without_json()
    {
        Assert.Null(JsonExtractor.Extract("no structured data here"));
        Assert.Null(JsonExtractor.Extract(null));
    }

    [Fact]
    public void JsonOutputParser_deserializes_typed_records()
    {
        var parsed = new JsonOutputParser<Person>().Invoke(Result("{\"name\":\"Ada\",\"age\":36}"));
        Assert.Equal("Ada", parsed.Name);
        Assert.Equal(36, parsed.Age);
    }

    [Fact]
    public void JsonOutputParser_tolerates_numbers_as_strings()
    {
        var parsed = new JsonOutputParser<Person>().Invoke(Result("{\"name\":\"Ada\",\"age\":\"36\"}"));
        Assert.Equal(36, parsed.Age);
    }

    [Fact]
    public void JsonOutputParser_throws_OutputParserException_on_garbage()
    {
        var exception = Assert.Throws<OutputParserException>(
            () => new JsonOutputParser<Person>().Invoke(Result("{\"name\":\"Ada\"")));
        Assert.NotNull(exception.RawOutput);
    }

    [Fact]
    public void StructuredOutputParser_generates_schema_from_type()
    {
        var parser = new StructuredOutputParser<Person>();
        Assert.Contains("\"properties\"", parser.SchemaJson);
        Assert.Contains("\"Name\"", parser.SchemaJson);
        Assert.Contains("\"required\"", parser.SchemaJson);
    }

    [Fact]
    public void StructuredOutputParser_instructions_mention_json_only()
    {
        var instructions = new StructuredOutputParser<Person>().GetFormatInstructions();
        Assert.Contains("ONLY", instructions);
        Assert.Contains("JSON", instructions);
    }

    [Fact]
    public void StructuredOutputParser_roundtrips_nested_types()
    {
        var parser = new StructuredOutputParser<Team>();
        var result = parser.Invoke(Result(
            "{\"project\":\"research\",\"members\":[{\"name\":\"Ada\",\"age\":36}],\"size\":\"medium\"}"));
        Assert.Equal("research", result.Project);
        Assert.Single(result.Members);
        Assert.Equal(PersonSize.Medium, result.Size);
    }

    [Fact]
    public void Model_with_structured_output_returns_typed_value()
    {
        var model = MockChatModel.Json(new { name = "Ada", age = 36 });
        var runnable = model.WithStructuredOutput<Person>();
        var person = runnable.Invoke("who are you?");
        Assert.Equal("Ada", person.Name);
    }

    [Fact]
    public void JsonSchemaGenerator_marks_enums_and_arrays()
    {
        var schema = JsonSchemaGenerator.FromType<Team>().ToJsonString();
        Assert.Contains("\"enum\"", schema);
        Assert.Contains("\"array\"", schema);
    }

    private sealed record Person(string Name, int Age);

    private sealed class Team
    {
        public string Project { get; set; } = string.Empty;
        public List<Person> Members { get; set; } = new();
        public PersonSize Size { get; set; }
    }

    private enum PersonSize { Small, Medium, Large }
}
