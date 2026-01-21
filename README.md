# WebChat - Azure OpenAI Chat with MCP Tool Integration

A lightweight ASP.NET Core web application that provides a chat interface powered by Azure OpenAI, with extensible tool-calling capabilities via the Model Context Protocol (MCP).

![.NET](https://img.shields.io/badge/.NET-9.0-512BD4)
![Azure OpenAI](https://img.shields.io/badge/Azure-OpenAI-0078D4)
![MCP](https://img.shields.io/badge/MCP-Protocol-green)

## Features

- **Azure OpenAI Integration**: Connect to Azure OpenAI deployments (GPT-4, GPT-4o-mini, etc.)
- **MCP Tool Calling**: Extensible tool integration via Model Context Protocol
- **Modern Web UI**: Clean, responsive chat interface
- **Multi-turn Conversations**: Maintains conversation history
- **Tool Loop Support**: Allows up to 3 tool invocations per request

## Project Structure

```
WebChat/
├── Program.cs              # Main chat application (API + MCP client)
├── WebChat.csproj          # Project file with dependencies
├── appsettings.json        # Application configuration
├── Properties/
│   └── launchSettings.json # Development environment settings
├── wwwroot/
│   ├── index.html          # Chat UI
│   ├── app.js              # Frontend JavaScript
│   └── styles.css          # Styling
├── McpServer/              # Included MCP server
│   ├── Program.cs          # MCP server implementation
│   └── McpHttpServer.csproj
└── WebChat.Tests/          # Unit tests (xUnit)
    └── McpHelpersTests.cs  # Tests for MCP helper methods
```

## Getting Started

### Prerequisites

- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- [Azure OpenAI Service](https://azure.microsoft.com/products/ai-services/openai-service) with a deployed model

### Configuration

This application requires the following environment variables:

| Variable | Description | Required |
|----------|-------------|----------|
| `AZURE_OPENAI_ENDPOINT` | Your Azure OpenAI resource endpoint URL | Yes |
| `AZURE_OPENAI_KEY` | Your Azure OpenAI API key | Yes |
| `AZURE_OPENAI_DEPLOYMENT` | The model deployment name (e.g., "gpt-4o-mini") | Yes |
| `MCP_SERVER_ENDPOINT` | MCP server URL (default: `http://localhost:5178/mcp`) | No |

### Option 1: Using launchSettings.json (Development Only)

1. Copy the template values in `Properties/launchSettings.json`
2. Replace placeholder values with your actual Azure OpenAI credentials:

```json
{
  "profiles": {
    "http": {
      "environmentVariables": {
        "AZURE_OPENAI_ENDPOINT": "https://your-resource-name.openai.azure.com/",
        "AZURE_OPENAI_KEY": "your-api-key-here",
        "AZURE_OPENAI_DEPLOYMENT": "your-deployment-name"
      }
    }
  }
}
```

> **Security Warning**: Never commit `launchSettings.json` with real credentials to source control!

### Option 2: Using Environment Variables (Recommended for Production)

Set environment variables in your shell:

**PowerShell:**
```powershell
$env:AZURE_OPENAI_ENDPOINT = "https://your-resource-name.openai.azure.com/"
$env:AZURE_OPENAI_KEY = "your-api-key-here"
$env:AZURE_OPENAI_DEPLOYMENT = "your-deployment-name"
```

**Bash:**
```bash
export AZURE_OPENAI_ENDPOINT="https://your-resource-name.openai.azure.com/"
export AZURE_OPENAI_KEY="your-api-key-here"
export AZURE_OPENAI_DEPLOYMENT="your-deployment-name"
```

### Option 3: Using Azure Key Vault (Recommended for Production)

For production deployments, **Azure Key Vault** provides the most secure way to manage secrets:

#### Why Use Key Vault?

- Secrets are encrypted at rest and in transit
- Access is controlled via Azure RBAC and policies
- Audit logging for all secret access
- Automatic secret rotation support
- No secrets in code or configuration files

#### Setting Up Key Vault

1. **Create an Azure Key Vault** in the Azure Portal or via CLI:
   ```bash
   az keyvault create --name your-keyvault-name --resource-group your-rg --location eastus
   ```

2. **Add your secrets** to Key Vault:
   ```bash
   az keyvault secret set --vault-name your-keyvault-name --name "AzureOpenAI--Endpoint" --value "https://your-resource.openai.azure.com/"
   az keyvault secret set --vault-name your-keyvault-name --name "AzureOpenAI--Key" --value "your-api-key"
   az keyvault secret set --vault-name your-keyvault-name --name "AzureOpenAI--Deployment" --value "your-deployment"
   ```

3. **Grant access** to your application (using Managed Identity in Azure):
   ```bash
   az keyvault set-policy --name your-keyvault-name --object-id <app-managed-identity-id> --secret-permissions get list
   ```

4. **Configure your application** to use Key Vault. Add to `Program.cs`:
   ```csharp
   using Azure.Identity;
   using Azure.Extensions.AspNetCore.Configuration.Secrets;

   var builder = WebApplication.CreateBuilder(args);

   // Add Azure Key Vault configuration
   var keyVaultUri = new Uri($"https://{builder.Configuration["KeyVaultName"]}.vault.azure.net/");
   builder.Configuration.AddAzureKeyVault(keyVaultUri, new DefaultAzureCredential());
   ```

5. **Access secrets** from configuration:
   ```csharp
   var endpoint = builder.Configuration["AzureOpenAI:Endpoint"];
   var key = builder.Configuration["AzureOpenAI:Key"];
   ```

For more details, see the [official Azure documentation](https://learn.microsoft.com/azure/key-vault/general/tutorial-net-create-vault-azure-web-app).

### Running the Application

You need to run both the MCP server and the chat application.

**Terminal 1 - Start the MCP Server:**
```bash
cd McpServer
dotnet run
```
The MCP server will start on `http://localhost:5178`

**Terminal 2 - Start the Chat Application:**
```bash
dotnet run
```
The chat app will start on `http://localhost:5236`

Open your browser to `http://localhost:5236` to use the chat interface.

## MCP Server (Included)

This repository includes a simple MCP server (`McpServer/`) with two demo tools:

| Tool | Description |
|------|-------------|
| `reverse_text` | Reverses the supplied text |
| `utc_now` | Returns the current UTC timestamp |

### Adding Custom Tools

To add your own tools, edit `McpServer/Program.cs`:

1. Add a new tool definition to the `tools` list:
   ```csharp
   new()
   {
       Name = "my_tool",
       Description = "Does something useful",
       Parameters = JsonDocument.Parse("""
       {
         "type":"object",
         "properties": {
           "param1": { "type":"string", "description":"Parameter description" }
         },
         "required":["param1"]
       }
       """).RootElement
   }
   ```

2. Add the implementation in `ExecuteTool()`:
   ```csharp
   case "my_tool":
   {
       var param1 = args.GetProperty("param1").GetString() ?? "";
       return "Result: " + param1;
   }
   ```

## MCP Protocol Details

The MCP server implements JSON-RPC 2.0 with these methods:

- `initialize` - Handshake endpoint
- `tools/list` - List available tools
- `tools/call` - Execute a tool

Example tool call flow:
1. User asks a question
2. LLM determines a tool is needed
3. Application calls MCP server with tool name and arguments
4. Tool result is fed back to LLM
5. LLM synthesizes final answer

## Running Tests

The project includes unit tests for the MCP helper methods:

```bash
cd WebChat.Tests
dotnet test
```

## Dependencies

| Package | Version | Purpose |
|---------|---------|---------|
| `Azure.AI.OpenAI` | 2.8.0-beta.1 | Azure OpenAI SDK |
| `Azure.Identity` | 1.17.1 | Azure authentication |
| `Azure.Extensions.AspNetCore.Configuration.Secrets` | 1.4.0 | Key Vault integration |
| `ModelContextProtocol` | 0.6.0-preview.1 | MCP support |

## Security Best Practices

1. **Never commit secrets** to source control
2. Use **Azure Key Vault** for production deployments
3. Enable **Managed Identity** for Azure-hosted applications
4. Restrict **CORS origins** in production
5. Use **HTTPS** in production environments
6. Regularly **rotate API keys**

## Contributing

1. Fork the repository
2. Create a feature branch (`git checkout -b feature/amazing-feature`)
3. Commit your changes (`git commit -m 'Add amazing feature'`)
4. Push to the branch (`git push origin feature/amazing-feature`)
5. Open a Pull Request

## License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.

## Acknowledgments

- [Azure OpenAI Service](https://azure.microsoft.com/products/ai-services/openai-service)
- [Model Context Protocol](https://modelcontextprotocol.io/)
- [ASP.NET Core](https://docs.microsoft.com/aspnet/core)
