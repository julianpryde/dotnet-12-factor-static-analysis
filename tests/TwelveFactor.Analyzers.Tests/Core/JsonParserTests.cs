using TwelveFactor.Analyzers.Json;

namespace TwelveFactor.Analyzers.Tests.Core;

public class JsonParserTests
{
    [Fact]
    public void Parses_jsonc_with_comments_and_trailing_commas()
    {
        var root = JsonParser.Parse("""
            {
              // line comment
              "a": [1, 2.5e3, -3,],
              /* block */ "b": { "c": "x\"yA", "d": true, "e": null, },
            }
            """);

        Assert.Equal(JsonValueKind.Object, root.Kind);
        Assert.Equal(3, root.GetProperty("a")!.Value.Items.Count);
        Assert.Equal("2.5e3", root.GetProperty("a")!.Value.Items[1].Text);
        var b = root.GetProperty("b")!.Value;
        Assert.Equal("x\"yA", b.GetProperty("c")!.Value.Text);
        Assert.Equal(JsonValueKind.True, b.GetProperty("d")!.Value.Kind);
        Assert.Equal(JsonValueKind.Null, b.GetProperty("e")!.Value.Kind);
    }

    [Fact]
    public void Records_spans()
    {
        const string text = """{ "key": "value" }""";
        var property = JsonParser.Parse(text).GetProperty("key")!;
        Assert.Equal("\"key\"", text.Substring(property.NameStart, property.NameEnd - property.NameStart));
        Assert.Equal("\"value\"", text.Substring(property.Value.Start, property.Value.Length));
    }

    [Theory]
    [InlineData("{", "Unterminated object")]
    [InlineData("{ \"a\" 1 }", "Expected ':'")]
    [InlineData("[1 2]", "Expected ','")]
    [InlineData("{ a: 1 }", "property name in double quotes")]
    [InlineData("\"abc", "Unterminated string")]
    [InlineData("{} {}", "after the JSON value")]
    [InlineData("/* open", "Unterminated comment")]
    public void Reports_errors(string text, string message)
    {
        var ex = Assert.Throws<JsonParseException>(() => JsonParser.Parse(text));
        Assert.Contains(message, ex.Message);
    }

    [Fact]
    public void Line_map_round_trips()
    {
        var map = new LineMap("ab\ncde\n\nf");
        Assert.Equal((1, 2), map.GetPosition(5));
        Assert.Equal((3, 0), map.GetPosition(8));
        Assert.Equal(5, map.GetOffset(1, 2));
    }
}
