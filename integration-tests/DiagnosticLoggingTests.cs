// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Agents;
using CopilotChat.WebApi.Plugins.Chat;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.KernelMemory;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// Unit tests for the LOG_QDRANT diagnostic toggle (DIAG-01) and the structured
/// JSON event shapes (DIAG-02/DIAG-03) implemented in <see cref="QdrantDiagnostics"/>
/// and consumed by <see cref="KernelMemoryRetriever"/>.
///
/// These tests are pure unit tests — no network or Qdrant connection required.
/// </summary>
public class DiagnosticLoggingTests
{
    // ─── Toggle tests (DIAG-01) ───────────────────────────────────────────────

    /// <summary>
    /// When LOG_QDRANT=debug the builder logging filter resolves the
    /// KernelMemoryRetriever category to Debug enabled.
    /// </summary>
    [Fact]
    public void LogQdrantToggle_DebugValue_RaisesCategory()
    {
        // Arrange
        Environment.SetEnvironmentVariable(QdrantDiagnostics.EnvVarName, "debug");
        try
        {
            var builder = WebApplication.CreateBuilder();

            // Act
            QdrantDiagnostics.ApplyLogQdrantFilter(builder);

            // Assert — build the app and verify the filter
            using var app = builder.Build();
            var logger = app.Services.GetRequiredService<ILogger<KernelMemoryRetriever>>();
            Assert.True(logger.IsEnabled(LogLevel.Debug),
                "Expected KernelMemoryRetriever logger to be enabled at Debug when LOG_QDRANT=debug");
        }
        finally
        {
            Environment.SetEnvironmentVariable(QdrantDiagnostics.EnvVarName, null);
        }
    }

    /// <summary>
    /// When LOG_QDRANT is unset the KernelMemoryRetriever category must NOT be
    /// enabled at Debug (stays at the appsettings default of Information).
    /// </summary>
    [Fact]
    public void LogQdrantToggle_Unset_DoesNotRaiseCategory()
    {
        // Arrange
        Environment.SetEnvironmentVariable(QdrantDiagnostics.EnvVarName, null);

        var builder = WebApplication.CreateBuilder();

        // Act
        QdrantDiagnostics.ApplyLogQdrantFilter(builder);

        // Assert — build the app and verify the filter is NOT applied
        using var app = builder.Build();
        var logger = app.Services.GetRequiredService<ILogger<KernelMemoryRetriever>>();
        Assert.False(logger.IsEnabled(LogLevel.Debug),
            "Expected KernelMemoryRetriever logger NOT to be enabled at Debug when LOG_QDRANT is unset");
    }

    /// <summary>
    /// LOG_QDRANT is case-insensitive: LOG_QDRANT=DEBUG (uppercase) also enables the filter.
    /// </summary>
    [Fact]
    public void LogQdrantToggle_IsCaseInsensitive()
    {
        // Arrange
        Environment.SetEnvironmentVariable(QdrantDiagnostics.EnvVarName, "DEBUG");
        try
        {
            var builder = WebApplication.CreateBuilder();

            // Act
            QdrantDiagnostics.ApplyLogQdrantFilter(builder);

            // Assert
            using var app = builder.Build();
            var logger = app.Services.GetRequiredService<ILogger<KernelMemoryRetriever>>();
            Assert.True(logger.IsEnabled(LogLevel.Debug),
                "Expected KernelMemoryRetriever logger to be enabled at Debug when LOG_QDRANT=DEBUG (uppercase)");
        }
        finally
        {
            Environment.SetEnvironmentVariable(QdrantDiagnostics.EnvVarName, null);
        }
    }

    /// <summary>
    /// When LOG_QDRANT=debug the builder logging filter raises BOTH the
    /// AgentMemoryPlugin and the KernelMemoryRetriever categories to Debug
    /// enabled under the single toggle (D-02 parity).
    /// </summary>
    [Fact]
    public void AgentMemoryPluginCategory_DebugValue_RaisesBothCategories()
    {
        // Arrange
        Environment.SetEnvironmentVariable(QdrantDiagnostics.EnvVarName, "debug");
        try
        {
            var builder = WebApplication.CreateBuilder();

            // Act
            QdrantDiagnostics.ApplyLogQdrantFilter(builder);

            // Assert — build the app and verify both filters
            using var app = builder.Build();
            var agentLogger = app.Services.GetRequiredService<ILogger<AgentMemoryPlugin>>();
            var legacyLogger = app.Services.GetRequiredService<ILogger<KernelMemoryRetriever>>();
            Assert.True(agentLogger.IsEnabled(LogLevel.Debug),
                "Expected AgentMemoryPlugin logger to be enabled at Debug when LOG_QDRANT=debug");
            Assert.True(legacyLogger.IsEnabled(LogLevel.Debug),
                "Expected KernelMemoryRetriever logger to ALSO be enabled at Debug when LOG_QDRANT=debug");
        }
        finally
        {
            Environment.SetEnvironmentVariable(QdrantDiagnostics.EnvVarName, null);
        }
    }

    /// <summary>
    /// When LOG_QDRANT is unset the AgentMemoryPlugin category must NOT be
    /// enabled at Debug (stays at the appsettings default of Information).
    /// </summary>
    [Fact]
    public void AgentMemoryPluginCategory_Unset_DoesNotRaiseCategory()
    {
        // Arrange
        Environment.SetEnvironmentVariable(QdrantDiagnostics.EnvVarName, null);

        var builder = WebApplication.CreateBuilder();

        // Act
        QdrantDiagnostics.ApplyLogQdrantFilter(builder);

        // Assert — build the app and verify the filter is NOT applied
        using var app = builder.Build();
        var agentLogger = app.Services.GetRequiredService<ILogger<AgentMemoryPlugin>>();
        Assert.False(agentLogger.IsEnabled(LogLevel.Debug),
            "Expected AgentMemoryPlugin logger NOT to be enabled at Debug when LOG_QDRANT is unset");
    }

    // ─── Query-event shape tests (DIAG-02) ───────────────────────────────────

    /// <summary>
    /// The serialized query-event JSON object must contain the required keys:
    /// event, collection, query, relevanceThreshold, topK, filters.
    /// </summary>
    [Fact]
    public void DiagnosticLogging_QueryEvent_ContainsRequiredKeys()
    {
        // Act
        var evt = QdrantDiagnostics.BuildQueryEvent(
            collection: "cc_user_ctx-default",
            query: "what is machine learning?",
            relevanceThreshold: 0.3f,
            topK: -1,
            filters: null);

        var json = System.Text.Json.JsonSerializer.Serialize(evt);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;

        // Assert all required keys are present
        Assert.True(root.TryGetProperty("event", out _), "Missing key: event");
        Assert.True(root.TryGetProperty("collection", out _), "Missing key: collection");
        Assert.True(root.TryGetProperty("query", out _), "Missing key: query");
        Assert.True(root.TryGetProperty("relevanceThreshold", out _), "Missing key: relevanceThreshold");
        Assert.True(root.TryGetProperty("topK", out _), "Missing key: topK");
        Assert.True(root.TryGetProperty("filters", out _), "Missing key: filters");
    }

    // ─── Result-event shape tests (DIAG-03) ──────────────────────────────────

    /// <summary>
    /// For a result whose Tags contain content_title but not video_title,
    /// the serialized element video_title must equal the content_title value.
    /// channel_name and timestamp_position must be null when absent from Tags.
    /// </summary>
    [Fact]
    public void DiagnosticLogging_ResultEvent_FallsBackToContentTitle()
    {
        // Arrange — build a Citation.Partition with only content_title in Tags
        var partition = new Citation.Partition
        {
            Text = "Some transcript chunk text",
            Relevance = 0.75f,
            Tags = new TagCollection
            {
                { "content_title", "My Fallback Video Title" },
                { "content_type", "video_transcript" },
            },
        };
        var citation = new Citation { Link = "https://example.com/video" };

        var memories = new List<(Citation, Citation.Partition)>
        {
            (citation, partition),
        };

        // Act
        var evt = QdrantDiagnostics.BuildResultEvent("test query", memories);
        var json = System.Text.Json.JsonSerializer.Serialize(evt);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;

        // Assert the results array element
        Assert.True(root.TryGetProperty("results", out var results), "Missing key: results");
        Assert.Equal(1, results.GetArrayLength());
        var first = results[0];

        Assert.True(first.TryGetProperty("video_title", out var videoTitle), "Missing key: video_title");
        Assert.Equal("My Fallback Video Title", videoTitle.GetString());

        Assert.True(first.TryGetProperty("channel_name", out var channelName), "Missing key: channel_name (should be null when absent)");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, channelName.ValueKind);

        Assert.True(first.TryGetProperty("timestamp_position", out var timestampPosition), "Missing key: timestamp_position (should be null when absent)");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, timestampPosition.ValueKind);
    }

    /// <summary>
    /// Chunk text longer than 500 characters must be truncated to 500 chars plus an ellipsis
    /// in the serialized result element.
    /// </summary>
    [Fact]
    public void DiagnosticLogging_ResultEvent_TruncatesChunkText()
    {
        // Arrange — build a partition with text exceeding 500 chars
        const int longLength = 600;
        var longText = new string('A', longLength);

        var partition = new Citation.Partition
        {
            Text = longText,
            Relevance = 0.5f,
            Tags = new TagCollection
            {
                { "video_title", "Test Video" },
            },
        };
        var citation = new Citation { Link = "https://example.com/video2" };

        var memories = new List<(Citation, Citation.Partition)>
        {
            (citation, partition),
        };

        // Act
        var evt = QdrantDiagnostics.BuildResultEvent("truncation test", memories);
        var json = System.Text.Json.JsonSerializer.Serialize(evt);
        using var doc = System.Text.Json.JsonDocument.Parse(json);

        var resultText = doc.RootElement
            .GetProperty("results")[0]
            .GetProperty("text")
            .GetString();

        // Assert
        Assert.NotNull(resultText);
        Assert.True(resultText!.Length <= 503,
            $"Expected text to be truncated to ≤503 chars (500 + ellipsis), got {resultText.Length}");
        Assert.True(resultText.EndsWith("..."),
            "Expected truncated text to end with ellipsis '...'");
        Assert.True(resultText.Length < longLength,
            "Expected text to be shorter than the original long text");
    }
}
