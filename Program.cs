
// =============================================================================
// Program.cs — ASP.NET Core Web API with Azure OpenAI and MCP (Model Context Protocol)
// =============================================================================
// 
// This application provides a simple chat interface that:
//   1. Connects to Azure OpenAI for LLM-powered conversations
//   2. Integrates with an MCP server for tool-calling capabilities
//   3. Serves a static web frontend for the chat UI
//
// Environment Variables Required:
//   - AZURE_OPENAI_ENDPOINT:   Your Azure OpenAI resource endpoint URL
//   - AZURE_OPENAI_KEY:        Your Azure OpenAI API key (or AZURE_OPENAI_API_KEY)
//   - AZURE_OPENAI_DEPLOYMENT: The deployment/model name (e.g., "gpt-4o-mini")
//
// Security Note:
//   For production, consider using Azure Key Vault instead of environment variables.
//   See README.md for Key Vault integration guidance.
//
// =============================================================================

using System.ClientModel;               // ApiKeyCredential
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.AI.OpenAI;                  // AzureOpenAIClient
using OpenAI.Chat;                      // ChatClient, ChatMessage*, ChatCompletionOptions
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

// =============================================================================
// Application Setup
// =============================================================================

var builder = WebApplication.CreateBuilder(args);

// Configure CORS policy for development
// In production, restrict origins to your specific domains
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .AllowAnyOrigin()    // TODO: Restrict in production
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

// Middleware pipeline
app.UseCors();
app.UseDefaultFiles();  // Automatically serves index.html from wwwroot
app.UseStaticFiles();   // Serves static files (CSS, JS) from wwwroot

// =============================================================================
// Azure OpenAI Configuration
// =============================================================================
// Retrieves configuration from environment variables.
// For production security, use Azure Key Vault instead.
// See: https://learn.microsoft.com/azure/key-vault/general/tutorial-net-create-vault-azure-web-app
static (Uri endpoint, ApiKeyCredential cred, string deployment) GetOpenAIConfig()
{
    var endpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT")
        ?? throw new InvalidOperationException("AZURE_OPENAI_ENDPOINT not set");
    var key = Environment.GetEnvironmentVariable("AZURE_OPENAI_KEY") 
              ?? Environment.GetEnvironmentVariable("AZURE_OPENAI_API_KEY")
        ?? throw new InvalidOperationException("AZURE_OPENAI_KEY or AZURE_OPENAI_API_KEY not set");
    var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT")
        ?? throw new InvalidOperationException("AZURE_OPENAI_DEPLOYMENT not set");

    return (new Uri(endpoint), new ApiKeyCredential(key), deployment);
}

var (endpoint, cred, deployment) = GetOpenAIConfig();

// Initialize Azure OpenAI client (using Azure.AI.OpenAI SDK v2.x)
var azureClient = new AzureOpenAIClient(endpoint, cred);
var chatClient  = azureClient.GetChatClient(deployment);

// =============================================================================
// MCP (Model Context Protocol) Integration
// =============================================================================
// Connects to a local MCP server to discover and invoke tools.
// The MCP server should be running on the specified endpoint.
// TODO: Ensure your MCP server is running before starting this application
var mcpEndpoint = Environment.GetEnvironmentVariable("MCP_SERVER_ENDPOINT") 
                  ?? "http://localhost:5178/mcp";
var mcp = new McpClient(mcpEndpoint);
await mcp.InitializeAsync();                 // Perform JSON-RPC handshake
var mcpTools = await mcp.ListToolsAsync();   // Discover available tools
var toolSummary = McpHelpers.BuildToolSummary(mcpTools);

Console.WriteLine($"[STARTUP] Connected to MCP server at {mcpEndpoint}");
Console.WriteLine($"[STARTUP] Discovered {mcpTools.Count} tool(s)");

// =============================================================================
// Chat API Endpoint
// =============================================================================
// POST /api/chat
// Accepts a JSON body with message history and returns the assistant's response.
// Supports automatic tool-calling via MCP when the LLM requests a tool.
app.MapPost("/api/chat", async (ChatRequest req) =>
{
    // System prompt instructs the LLM on tool-calling conventions.
    // Uses verbatim string (@"") to avoid brace escaping issues.
    var systemPrompt = @"
You are a helpful, concise engineering assistant.
You have access to external Tools via a tool-calling convention.

Tools available:
" + toolSummary + @"

When a tool is needed to best answer the user, respond with ONLY a single JSON object:
{
  ""tool"": ""<toolName>"",
  ""arguments"": { ... }
}
Do not add any extra text, code fences, or explanation around that JSON.

After a tool result is provided to you, produce a clear, final answer for the user.
If no tool is needed, respond normally with text.
";

    // Build chat message history from the request
    // Starts with system prompt, then adds user/assistant turns from the frontend
    var messages = new List<ChatMessage> { new SystemChatMessage(systemPrompt) };

    foreach (var m in req.Messages)
    {
        var role = m.Role?.ToLowerInvariant();
        if (role == "assistant")
            messages.Add(new AssistantChatMessage(m.Content));
        else if (role == "system")
            messages.Add(new SystemChatMessage(m.Content));
        else
            messages.Add(new UserChatMessage(m.Content));
    }

    // 2.1.0: use ChatCompletionOptions (OpenAI.Chat namespace)
    // Configure chat completion options
    var options = new ChatCompletionOptions
    {
        Temperature = 1f,  // Adjust for more/less creative responses
    };

    // Tool-call loop: allows the LLM to invoke up to 3 tools per request
    // This enables multi-step reasoning with tool assistance
    const int maxToolCalls = 3;
    for (var i = 0; i < maxToolCalls; i++)
    {
        var result = await chatClient.CompleteChatAsync(messages, options);
        var replyText = result.Value.Content?.LastOrDefault()?.Text ?? string.Empty;

        // Try to parse a tool-call JSON
        if (McpHelpers.TryParseToolCall(replyText, out var toolName, out var args))
        {
            Console.WriteLine($"[CHAT] LLM requested tool: {toolName}");
            // Call MCP server -> tools/call
            string toolOutput;
            try
            {
                toolOutput = await mcp.CallAsync(toolName!, args);
            }
            catch (Exception ex)
            {
                toolOutput = $"<tool_error name=\"{toolName}\">{ex.Message}</tool_error>";
            }

            // Keep the assistant's tool-call message (so model can see what it asked)
            messages.Add(new AssistantChatMessage(replyText));

            // Provide the tool result to the model in a structured way
            messages.Add(new SystemChatMessage(
                $"<tool_result name=\"{toolName}\">{toolOutput}</tool_result>"));

            // Ask model to continue and synthesize the final answer
            continue;
        }

        // No tool call → final answer
        return Results.Json(new ChatResponse(replyText));
    }

    // Safety fallback if model keeps asking for tools
    return Results.Json(new ChatResponse(
        "I tried multiple tool calls but couldn't complete the request. Please rephrase or provide more details."));
});

app.Run();


// =============================================================================
// Data Transfer Objects (DTOs)
// =============================================================================
// These records define the JSON structure for API requests and responses.

/// <summary>
/// Represents a single turn in the conversation (user or assistant message).
/// </summary>
public record ChatTurn(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

/// <summary>
/// The request body for POST /api/chat
/// </summary>
public record ChatRequest(
    [property: JsonPropertyName("messages")] List<ChatTurn> Messages);

/// <summary>
/// The response body for POST /api/chat
/// </summary>
public record ChatResponse(
    [property: JsonPropertyName("reply")] string Reply);


// =============================================================================
// MCP (Model Context Protocol) Helpers and Client
// =============================================================================
public static class McpHelpers
{
    public static string BuildToolSummary(IReadOnlyList<McpToolDef> tools)
    {
        var sb = new StringBuilder();
        foreach (var t in tools)
        {
            var schema = t.JsonSchema.GetRawText();
            if (schema.Length > 200) schema = schema.Substring(0, 200) + "...";
            sb.AppendLine($"- {t.Name}: {t.Description} | schema: {schema}");
        }
        return sb.ToString();
    }

    // Tries to parse the assistant text as a tool-call JSON.
    // Accepts either raw JSON or JSON shown inside a ```json fenced block.
    public static bool TryParseToolCall(string text, out string? toolName, out JsonElement? args)
    {
        toolName = null;
        args = null;

        string candidate = ExtractJsonCandidate(text);

        try
        {
            using var doc = JsonDocument.Parse(candidate);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("tool", out var nameEl) &&
                nameEl.ValueKind == JsonValueKind.String)
            {
                toolName = nameEl.GetString();
                if (root.TryGetProperty("arguments", out var argsEl))
                    args = argsEl.Clone();
                else
                    args = JsonDocument.Parse("{}").RootElement;

                return true;
            }
        }
        catch
        {
            // not JSON or not our schema → ignore
        }

        return false;
    }

    /// <summary>
    /// Extracts JSON from text, handling markdown code fences.
    /// </summary>
    private static string ExtractJsonCandidate(string text)
    {
        // Look for ```json ... ``` fenced code block
        var startFence = text.IndexOf("```json", StringComparison.OrdinalIgnoreCase);
        if (startFence >= 0)
        {
            var start = startFence + "```json".Length;
            var endFence = text.IndexOf("```", start, StringComparison.Ordinal);
            if (endFence > start) return text.Substring(start, endFence - start).Trim();
        }

        var altFence = text.IndexOf("```", StringComparison.Ordinal);
        if (altFence >= 0)
        {
            var start = altFence + "```".Length;
            var endFence = text.IndexOf("```", start, StringComparison.Ordinal);
            if (endFence > start) return text.Substring(start, endFence - start).Trim();
        }

        // fallback to the whole text
        return text.Trim();
    }
}

/// <summary>
/// Minimal HTTP client for MCP (Model Context Protocol) servers.
/// Implements JSON-RPC 2.0 over HTTP for tool discovery and invocation.
/// </summary>
public sealed class McpClient
{
    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private int _id = 0;

    public McpClient(string mcpEndpoint)
    {
        _http = new HttpClient();
        _endpoint = new Uri(mcpEndpoint);
    }

    /// <summary>
    /// Performs the MCP initialization handshake.
    /// </summary>
    public async Task InitializeAsync()
        => await RpcAsync("initialize", new { });

    /// <summary>
    /// Lists all available tools from the MCP server.
    /// </summary>
    public async Task<IReadOnlyList<McpToolDef>> ListToolsAsync()
    {
        using var doc = await RpcAsync("tools/list", new { });
        var list = new List<McpToolDef>();
        foreach (var t in doc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray())
        {
            list.Add(new McpToolDef(
                t.GetProperty("name").GetString()!,
                t.GetProperty("description").GetString()!,
                t.GetProperty("inputSchema").Clone()));
        }
        return list;
    }

    /// <summary>
    /// Invokes a tool on the MCP server with the given arguments.
    /// </summary>
    public async Task<string> CallAsync(string name, JsonElement? args)
    {
        using var doc = await RpcAsync("tools/call", new { name, arguments = args });
        return doc.RootElement.GetProperty("result").GetProperty("content").GetString()!;
    }

    /// <summary>
    /// Sends a JSON-RPC 2.0 request to the MCP server.
    /// </summary>
    private async Task<JsonDocument> RpcAsync(string method, object? @params)
    {
        var payload = new
        {
            jsonrpc = "2.0",
            id = Interlocked.Increment(ref _id),
            method,
            @params
        };
        var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        var resp = await _http.PostAsync(_endpoint, content);
        resp.EnsureSuccessStatusCode();
        var stream = await resp.Content.ReadAsStreamAsync();
        return await JsonDocument.ParseAsync(stream);
    }
}

/// <summary>
/// Represents an MCP tool definition with its name, description, and JSON schema.
/// </summary>
public record McpToolDef(
    string Name,
    string Description,
    JsonElement JsonSchema);