// =============================================================================
// Unit Tests for McpHelpers
// =============================================================================
// Tests the JSON parsing and tool-call extraction logic.

using System.Text.Json;
using Xunit;

namespace WebChat.Tests;

/// <summary>
/// Tests for McpHelpers.TryParseToolCall method.
/// </summary>
public class TryParseToolCallTests
{
    [Fact]
    public void TryParseToolCall_ValidToolCallJson_ReturnsTrue()
    {
        // Arrange
        var json = """{"tool": "get_weather", "arguments": {"city": "Seattle"}}""";

        // Act
        var result = McpHelpers.TryParseToolCall(json, out var toolName, out var args);

        // Assert
        Assert.True(result);
        Assert.Equal("get_weather", toolName);
        Assert.NotNull(args);
        Assert.Equal("Seattle", args.Value.GetProperty("city").GetString());
    }

    [Fact]
    public void TryParseToolCall_ValidToolCallWithoutArguments_ReturnsTrue()
    {
        // Arrange
        var json = """{"tool": "list_files"}""";

        // Act
        var result = McpHelpers.TryParseToolCall(json, out var toolName, out var args);

        // Assert
        Assert.True(result);
        Assert.Equal("list_files", toolName);
        Assert.NotNull(args);
        Assert.Equal(JsonValueKind.Object, args.Value.ValueKind);
    }

    [Fact]
    public void TryParseToolCall_JsonInCodeFence_ReturnsTrue()
    {
        // Arrange
        var text = """
            Here's the tool call:
            ```json
            {"tool": "search", "arguments": {"query": "test"}}
            ```
            """;

        // Act
        var result = McpHelpers.TryParseToolCall(text, out var toolName, out var args);

        // Assert
        Assert.True(result);
        Assert.Equal("search", toolName);
    }

    [Fact]
    public void TryParseToolCall_JsonInPlainCodeFence_ReturnsTrue()
    {
        // Arrange
        var text = """
            ```
            {"tool": "calculate", "arguments": {"expression": "2+2"}}
            ```
            """;

        // Act
        var result = McpHelpers.TryParseToolCall(text, out var toolName, out var args);

        // Assert
        Assert.True(result);
        Assert.Equal("calculate", toolName);
    }

    [Fact]
    public void TryParseToolCall_PlainTextResponse_ReturnsFalse()
    {
        // Arrange
        var text = "I can help you with that question. The answer is 42.";

        // Act
        var result = McpHelpers.TryParseToolCall(text, out var toolName, out var args);

        // Assert
        Assert.False(result);
        Assert.Null(toolName);
        Assert.Null(args);
    }

    [Fact]
    public void TryParseToolCall_JsonWithoutToolProperty_ReturnsFalse()
    {
        // Arrange
        var json = """{"name": "get_weather", "args": {"city": "Seattle"}}""";

        // Act
        var result = McpHelpers.TryParseToolCall(json, out var toolName, out var args);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void TryParseToolCall_InvalidJson_ReturnsFalse()
    {
        // Arrange
        var text = "{ invalid json }";

        // Act
        var result = McpHelpers.TryParseToolCall(text, out var toolName, out var args);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void TryParseToolCall_EmptyString_ReturnsFalse()
    {
        // Arrange
        var text = "";

        // Act
        var result = McpHelpers.TryParseToolCall(text, out var toolName, out var args);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void TryParseToolCall_ToolPropertyIsNotString_ReturnsFalse()
    {
        // Arrange
        var json = """{"tool": 123, "arguments": {}}""";

        // Act
        var result = McpHelpers.TryParseToolCall(json, out var toolName, out var args);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void TryParseToolCall_ComplexArguments_ParsesCorrectly()
    {
        // Arrange
        var json = """
            {
                "tool": "create_file",
                "arguments": {
                    "path": "/tmp/test.txt",
                    "content": "Hello World",
                    "overwrite": true,
                    "permissions": 644
                }
            }
            """;

        // Act
        var result = McpHelpers.TryParseToolCall(json, out var toolName, out var args);

        // Assert
        Assert.True(result);
        Assert.Equal("create_file", toolName);
        Assert.Equal("/tmp/test.txt", args!.Value.GetProperty("path").GetString());
        Assert.Equal("Hello World", args.Value.GetProperty("content").GetString());
        Assert.True(args.Value.GetProperty("overwrite").GetBoolean());
        Assert.Equal(644, args.Value.GetProperty("permissions").GetInt32());
    }
}

/// <summary>
/// Tests for McpHelpers.BuildToolSummary method.
/// </summary>
public class BuildToolSummaryTests
{
    [Fact]
    public void BuildToolSummary_EmptyList_ReturnsEmptyString()
    {
        // Arrange
        var tools = new List<McpToolDef>();

        // Act
        var result = McpHelpers.BuildToolSummary(tools);

        // Assert
        Assert.Equal("", result);
    }

    [Fact]
    public void BuildToolSummary_SingleTool_ReturnsFormattedString()
    {
        // Arrange
        var schema = JsonDocument.Parse("""{"type": "object"}""").RootElement;
        var tools = new List<McpToolDef>
        {
            new McpToolDef("test_tool", "A test tool", schema)
        };

        // Act
        var result = McpHelpers.BuildToolSummary(tools);

        // Assert
        Assert.Contains("test_tool", result);
        Assert.Contains("A test tool", result);
    }

    [Fact]
    public void BuildToolSummary_LongSchema_TruncatesTo200Chars()
    {
        // Arrange
        var longSchema = new string('x', 300);
        var schema = JsonDocument.Parse($"\"{longSchema}\"").RootElement;
        var tools = new List<McpToolDef>
        {
            new McpToolDef("tool", "desc", schema)
        };

        // Act
        var result = McpHelpers.BuildToolSummary(tools);

        // Assert
        Assert.Contains("...", result);
    }

    [Fact]
    public void BuildToolSummary_MultipleTools_ReturnsAllTools()
    {
        // Arrange
        var schema = JsonDocument.Parse("{}").RootElement;
        var tools = new List<McpToolDef>
        {
            new McpToolDef("tool1", "First tool", schema),
            new McpToolDef("tool2", "Second tool", schema),
            new McpToolDef("tool3", "Third tool", schema)
        };

        // Act
        var result = McpHelpers.BuildToolSummary(tools);

        // Assert
        Assert.Contains("tool1", result);
        Assert.Contains("tool2", result);
        Assert.Contains("tool3", result);
        Assert.Contains("First tool", result);
        Assert.Contains("Second tool", result);
        Assert.Contains("Third tool", result);
    }
}
