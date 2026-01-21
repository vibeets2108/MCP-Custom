// =============================================================================
// McpServer - A Simple MCP (Model Context Protocol) HTTP Server
// =============================================================================
//
// This is a minimal implementation of an MCP server that exposes tools
// over HTTP using JSON-RPC 2.0. It provides sample tools that can be
// called by the WebChat application.
//
// Endpoints:
//   POST /mcp - JSON-RPC 2.0 endpoint for MCP protocol
//
// Supported Methods:
//   - initialize: Handshake and capability exchange
//   - tools/list: List all available tools
//   - tools/call: Execute a tool with arguments
//
// Available Tools:
//   - reverse_text: Reverses the supplied text
//   - utc_now: Returns the current UTC timestamp
//
// =============================================================================

using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// JSON serialization options for consistent formatting
var jsonOptions = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false
};

var app = builder.Build();

// =============================================================================
// Tool Registry
// =============================================================================
// Define the tools available in this MCP server.
// Each tool has a name, description, and JSON Schema for its parameters.

var tools = new List<McpTool>
{
    new()
    {
        Name = "reverse_text",
        Description = "Reverses the supplied text.",
        // Simple JSON Schema for the tool parameters
        Parameters = JsonDocument.Parse("""
        {
          "type":"object",
          "properties": {
            "text": { "type":"string", "description":"Text to reverse" }
          },
          "required":["text"],
          "additionalProperties": false
        }
        """).RootElement
    },
    new()
    {
        Name = "utc_now",
        Description = "Returns the current UTC timestamp (ISO 8601).",
        Parameters = JsonDocument.Parse("""
        { "type":"object", "properties":{}, "additionalProperties": false }
        """).RootElement
    }
};

// =============================================================================
// MCP Endpoint
// =============================================================================
// Handles both single JSON-RPC requests and batch requests (arrays).

app.MapPost("/mcp", async (HttpContext http) =>
{
    using var doc = await JsonDocument.ParseAsync(http.Request.Body);
    if (doc.RootElement.ValueKind == JsonValueKind.Array)
    {
        var results = new List<JsonElement>();
        foreach (var reqEl in doc.RootElement.EnumerateArray())
        {
            results.Add(HandleRpc(reqEl, tools, jsonOptions));
        }
        await http.Response.WriteAsJsonAsync(results, jsonOptions);
        return;
    }
    var single = HandleRpc(doc.RootElement, tools, jsonOptions);
    await http.Response.WriteAsJsonAsync(single, jsonOptions);
});

// Start the server on port 5178 (must match MCP_SERVER_ENDPOINT in WebChat)
Console.WriteLine("[MCP] Server starting on http://localhost:5178");
Console.WriteLine("[MCP] Available tools: reverse_text, utc_now");
app.Run("http://localhost:5178");

// =============================================================================
// JSON-RPC Handler
// =============================================================================
// Processes individual JSON-RPC requests and routes to appropriate handler.

static JsonElement HandleRpc(JsonElement reqEl, List<McpTool> tools, JsonSerializerOptions jsonOptions)
{
    var id = reqEl.TryGetProperty("id", out var idEl) ? idEl.Clone() : default;
    var method = reqEl.GetProperty("method").GetString();

    try
    {
        switch (method)
        {
            case "initialize":
                return JsonToElement(new JsonRpcResponse
                {
                    Id = id,
                    Result = JsonSerializer.SerializeToElement(new
                    {
                        protocolVersion = "2024-11-01", // arbitrary label
                        serverInfo = new { name = "McpHttpServer", version = "0.1.0" },
                        capabilities = new
                        {
                            tools = new { list = true, call = true }
                        }
                    }, jsonOptions)
                }, jsonOptions);

            case "tools/list":
                return JsonToElement(new JsonRpcResponse
                {
                    Id = id,
                    Result = JsonSerializer.SerializeToElement(new
                    {
                        tools = tools.Select(t => new
                        {
                            name = t.Name,
                            description = t.Description,
                            inputSchema = t.Parameters
                        })
                    }, jsonOptions)
                }, jsonOptions);

            case "tools/call":
                {
                    var @params = reqEl.GetProperty("params");
                    var name = @params.GetProperty("name").GetString()!;
                    var arguments = @params.TryGetProperty("arguments", out var argsEl)
                        ? argsEl
                        : default;

                    var resultText = ExecuteTool(name, arguments, tools, jsonOptions);

                    return JsonToElement(new JsonRpcResponse
                    {
                        Id = id,
                        Result = JsonSerializer.SerializeToElement(new
                        {
                            content = resultText
                        }, jsonOptions)
                    }, jsonOptions);
                }

            default:
                return JsonToElement(JsonRpcError(id, -32601, $"Method not found: {method}"), jsonOptions);
        }
    }
    catch (Exception ex)
    {
        return JsonToElement(JsonRpcError(id, -32603, ex.Message), jsonOptions);
    }
}

/// <summary>
/// Executes a tool by name with the provided arguments.
/// Add new tool implementations here.
/// </summary>
static string ExecuteTool(string name, JsonElement args, List<McpTool> tools, JsonSerializerOptions jsonOptions)
{
    switch (name)
    {
        case "reverse_text":
        {
            var text = args.GetProperty("text").GetString() ?? "";
            return new string(text.Reverse().ToArray());
        }
        case "utc_now":
        {
            return DateTimeOffset.UtcNow.ToString("o");
        }
        default:
            throw new InvalidOperationException($"Unknown tool: {name}");
    }
}

// =============================================================================
// Helper Methods and Models
// =============================================================================

static JsonRpcResponse JsonRpcError(JsonElement id, int code, string message) =>
    new JsonRpcResponse
    {
        Id = id,
        Error = new JsonRpcError { Code = code, Message = message }
    };

static JsonElement JsonToElement<T>(T obj, JsonSerializerOptions options) =>
    JsonSerializer.Deserialize<JsonElement>(JsonSerializer.Serialize(obj, options));

/// <summary>
/// Represents an MCP tool definition.
/// </summary>
record McpTool
{
    public string Name { get; init; } = default!;
    public string Description { get; init; } = default!;
    public JsonElement Parameters { get; init; }
}

/// <summary>
/// JSON-RPC 2.0 response structure.
/// </summary>
record JsonRpcResponse
{
    [JsonPropertyName("jsonrpc")] public string JsonRpc => "2.0";
    [JsonPropertyName("id")] public JsonElement Id { get; init; }
    [JsonPropertyName("result")] public JsonElement? Result { get; init; }
    [JsonPropertyName("error")] public JsonRpcError? Error { get; init; }
}

/// <summary>
/// JSON-RPC 2.0 error structure.
/// </summary>
record JsonRpcError
{
    [JsonPropertyName("code")] public int Code { get; init; }
    [JsonPropertyName("message")] public string Message { get; init; } = default!;
}
