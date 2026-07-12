// Copyright (c) Microsoft. All rights reserved.

using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using CopilotChat.WebApi.Extensions;
using CopilotChat.WebApi.Hubs;
using CopilotChat.WebApi.Services;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.ApplicationInsights.Extensibility.Implementation;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace CopilotChat.WebApi;

/// <summary>
/// Chat Copilot Service
/// </summary>
public sealed class Program
{
    /// <summary>
    /// Entry point
    /// </summary>
    /// <param name="args">Web application command-line arguments.</param>
    // ReSharper disable once InconsistentNaming
    public static async Task Main(string[] args)
    {
        // Enable SK OpenTelemetry diagnostics (non-sensitive spans — no prompt/completion content)
        // Must be set before any kernel is created (RESEARCH.md Pitfall 3), so it lives at the very
        // top of Main ahead of all service registration — an IStartupFilter or eager kernel
        // resolution during registration would otherwise silently miss it.
        AppContext.SetSwitch("Microsoft.SemanticKernel.Experimental.GenAI.EnableOTelDiagnostics", true);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        // Load in configuration settings from appsettings.json, user-secrets, key vaults, etc...
        builder.Host.AddConfiguration();

        // DIAG-01: Apply LOG_QDRANT=debug toggle AFTER AddConfiguration so this filter
        // overrides the appsettings.json Information default for KernelMemoryRetriever.
        // Requires only a pod restart (no rebuild) to enable/disable.
        CopilotChat.WebApi.Plugins.Chat.QdrantDiagnostics.ApplyLogQdrantFilter(builder);

        builder.WebHost.UseUrls(); // Disables endpoint override warning message when using IConfiguration for Kestrel endpoint.

        // Add in configuration options and required services.
        builder.Services
            .AddSingleton<ILogger>(sp => sp.GetRequiredService<ILogger<Program>>()) // some services require an un-templated ILogger
            .AddOptions(builder.Configuration)
            .AddPersistentChatStore()
            .AddPlugins(builder.Configuration)
            .AddChatCopilotAuthentication(builder.Configuration)
            .AddChatCopilotAuthorization()
            .AddUserKernelServices()
            .AddUserApiKeyServices()
            .AddKbStatsServices();

        // Configure and add semantic services
        builder
            .AddBotConfig()
            .AddSemanticKernelServices()
            .AddKernelMemoryServices();

        // Add SignalR as the real time relay service with optimized HTTP WebSocket settings
        builder.Services.AddSignalR(options =>
        {
            options.EnableDetailedErrors = true;
            options.KeepAliveInterval = TimeSpan.FromSeconds(15); // Match client expectation
            options.ClientTimeoutInterval = TimeSpan.FromSeconds(30); // 2x keep-alive interval
            options.MaximumReceiveMessageSize = 1024 * 1024; // 1MB
        });

        // Wire OpenTelemetry tracing and metrics for SK function-invocation spans and token metrics (TEL-01/02/03)
        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing =>
            {
                // OpenTelemetry .NET SDK 1.9 does NOT support wildcards in AddSource (wildcard
                // support arrived in 1.10+). List SK ActivitySource names explicitly so the
                // trace pipeline actually subscribes. AddMeter wildcards work fine in 1.9,
                // which is why the metrics half of the wiring works regardless.
                tracing.AddSource("Microsoft.SemanticKernel");
                tracing.AddSource("Microsoft.SemanticKernel.Diagnostics");
                tracing.AddSource("Microsoft.SemanticKernel.Connectors.OpenAI");
                tracing.AddSource("Microsoft.SemanticKernel.Connectors.AzureOpenAI");
                tracing.AddSource("Microsoft.SemanticKernel.Connectors.Google");
                tracing.AddSource("Microsoft.SemanticKernel.Connectors.Anthropic");
                if (builder.Environment.IsDevelopment())
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.AddMeter("Microsoft.SemanticKernel*");
                // OBS-03 — subscribe the custom agent-turn meter (webapi/Agents/AgentTelemetry.cs).
                // Console exporter below already covers all registered meters; no separate gate needed.
                metrics.AddMeter("CopilotChat.Agents");
                if (builder.Environment.IsDevelopment())
                {
                    metrics.AddConsoleExporter();
                }
            });

        // Add AppInsights telemetry
        builder.Services
            .AddHttpContextAccessor()
            .AddApplicationInsightsTelemetry(options => { options.ConnectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]; })
            .AddSingleton<ITelemetryInitializer, AppInsightsUserTelemetryInitializerService>()
            .AddLogging(logBuilder => logBuilder.AddApplicationInsights())
            .AddSingleton<ITelemetryService, AppInsightsTelemetryService>();

        TelemetryDebugWriter.IsTracingDisabled = Debugger.IsAttached;

        // Add named HTTP clients for IHttpClientFactory
        builder.Services.AddHttpClient();

        // Add in the rest of the services.
        builder.Services
            .AddMaintenanceServices()
            .AddEndpointsApiExplorer()
            .AddSwaggerGen()
            .AddCorsPolicy(builder.Configuration)
            .AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
            });
        builder.Services.AddHealthChecks();

        // Configure middleware and endpoints
        WebApplication app = builder.Build();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<MaintenanceMiddleware>();
        app.MapControllers()
            .RequireAuthorization();
        app.MapHealthChecks("/healthz");

        // Add Chat Copilot hub for real time communication
        app.MapHub<MessageRelayHub>("/messageRelayHub");

        // Enable Swagger for development environments.
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();

            // Redirect root URL to Swagger UI URL
            app.MapWhen(
                context => context.Request.Path == "/",
                appBuilder =>
                    appBuilder.Run(
                        async context => await Task.Run(() => context.Response.Redirect("/swagger"))));
        }

        // Start the service
        Task runTask = app.RunAsync();

        // Log the health probe URL for users to validate the service is running.
        try
        {
            string? address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
            app.Services.GetRequiredService<ILogger>().LogInformation("Health probe: {0}/healthz", address);
        }
        catch (ObjectDisposedException)
        {
            // We likely failed startup which disposes 'app.Services' - don't attempt to display the health probe URL.
        }

        // Wait for the service to complete.
        await runTask;
    }
}
