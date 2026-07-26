using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using InputMcp.Consent;
using InputMcp.Input;

// Must run before any coordinate is read or synthesized, or Windows reports virtualised
// coordinates and clicks land in the wrong place on scaled displays.
NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DpiAwarenessPerMonitorV2);

if (ConsentGate.IsAutoApproveEnabled)
{
    await Console.Error.WriteLineAsync(
        "WARNING: INPUT_MCP_UNSAFE_AUTO_APPROVE=1 — approval dialogs are disabled. For testing only.");
}

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// stdout carries the MCP protocol, so all logging has to go to stderr.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
