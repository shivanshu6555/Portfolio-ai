using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Standalone MCP Server for Portfolio Theme Registry.
// Uses stdio transport so it can be launched by:
//   - Our .NET AI Pipeline (MCP Client)
//   - Claude Desktop / VS Code / Antigravity / MCP Inspector
var builder = Host.CreateApplicationBuilder(args);

// Stdio MCP servers must write logs to stderr (stdout carries JSON-RPC frames).
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
