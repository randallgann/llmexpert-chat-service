// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Microsoft.KernelMemory;

namespace CopilotChat.WebApi.Plugins.Chat;

/// <summary>
/// Static helper that centralises the LOG_QDRANT diagnostic toggle and the structured
/// JSON event builders used by <see cref="KernelMemoryRetriever"/>.
///
/// All public members are intentionally thin so they can be exercised directly
/// from unit tests without spinning up a full WebApplication.
/// </summary>
public static class QdrantDiagnostics
{
    /// <summary>
    /// The environment variable name that enables Qdrant diagnostic logging.
    /// Set to <c>debug</c> (case-insensitive) to enable <see cref="LogLevel.Debug"/>
    /// for the <see cref="KernelMemoryRetriever"/> logger category.
    /// </summary>
    public const string EnvVarName = "LOG_QDRANT";

    /// <summary>
    /// The fully-qualified logger category for <see cref="KernelMemoryRetriever"/>.
    /// Must match the exact namespace + class name or the filter silently has no effect (Pitfall 1).
    /// </summary>
    public const string KernelMemoryRetrieverCategory =
        "CopilotChat.WebApi.Plugins.Chat.KernelMemoryRetriever";

    /// <summary>
    /// The fully-qualified logger category for <see cref="CopilotChat.WebApi.Agents.AgentMemoryPlugin"/>.
    /// Must match the exact namespace + class name or the filter silently has no effect (Pitfall 1).
    /// </summary>
    public const string AgentMemoryPluginCategory =
        "CopilotChat.WebApi.Agents.AgentMemoryPlugin";

    /// <summary>
    /// Maximum chunk text length before truncation in result-set log events (DIAG-03).
    /// Chunk text exceeding this length is truncated and an ellipsis appended.
    /// </summary>
    private const int MaxChunkTextLength = 500;

    /// <summary>
    /// Reads the <c>LOG_QDRANT</c> environment variable and, when its value equals
    /// <c>debug</c> (case-insensitive), adds a logging filter that raises the
    /// <see cref="KernelMemoryRetriever"/> category to <see cref="LogLevel.Debug"/>.
    ///
    /// Must be called after <c>builder.Host.AddConfiguration()</c> so the filter
    /// overrides any <c>appsettings.json</c> default (Pitfall 2).
    /// </summary>
    /// <param name="builder">The <see cref="WebApplicationBuilder"/> being configured.</param>
    public static void ApplyLogQdrantFilter(WebApplicationBuilder builder)
    {
        var logQdrant = Environment.GetEnvironmentVariable(EnvVarName);
        if (string.Equals(logQdrant, "debug", StringComparison.OrdinalIgnoreCase))
        {
            builder.Logging.AddFilter(KernelMemoryRetrieverCategory, LogLevel.Debug);
            builder.Logging.AddFilter(AgentMemoryPluginCategory, LogLevel.Debug);
            Console.WriteLine($"[QdrantDiagnostics] LOG_QDRANT=debug — KernelMemoryRetriever + AgentMemoryPlugin debug logging enabled");
        }
    }

    /// <summary>
    /// Builds a structured query-event object suitable for JSON serialisation and
    /// emission as a single <c>QDRANT_QUERY</c> log line.
    /// </summary>
    /// <param name="collection">The Qdrant collection name being searched.</param>
    /// <param name="query">The query text sent to the vector store.</param>
    /// <param name="relevanceThreshold">The minimum relevance score applied to results.</param>
    /// <param name="topK">The maximum number of results requested (<c>-1</c> when unlimited).</param>
    /// <param name="filters">Optional filter description (e.g. chatId/memoryName); <c>null</c> when no filter is applied.</param>
    /// <returns>An anonymous object ready to be passed to <see cref="System.Text.Json.JsonSerializer.Serialize"/>.</returns>
    public static object BuildQueryEvent(
        string collection,
        string query,
        float relevanceThreshold,
        int topK,
        object? filters)
    {
        return new
        {
            @event = "qdrant_query",
            collection,
            query,
            relevanceThreshold,
            topK,
            filters,
        };
    }

    /// <summary>
    /// Builds a structured result-set event object from a list of
    /// (<see cref="Citation"/>, <see cref="Citation.Partition"/>) tuples.
    ///
    /// Each element in the <c>results</c> array includes:
    /// <list type="bullet">
    ///   <item><description><c>score</c> — <see cref="Citation.Partition.Relevance"/>.</description></item>
    ///   <item><description><c>video_title</c> — Tags key <c>video_title</c> with fallback to <c>content_title</c>; <c>null</c> when absent.</description></item>
    ///   <item><description><c>channel_name</c> — Tags key <c>channel_name</c>; <c>null</c> when absent.</description></item>
    ///   <item><description><c>timestamp_position</c> — Tags key <c>start_time</c>; <c>null</c> when absent.</description></item>
    ///   <item><description><c>text</c> — <see cref="Citation.Partition.Text"/> truncated to 500 chars + ellipsis.</description></item>
    /// </list>
    /// Results are ordered by <c>score</c> descending.
    /// </summary>
    /// <param name="query">The original query text (echoed in the event for correlation).</param>
    /// <param name="memories">The full list of memory tuples returned by all parallel searches.</param>
    /// <returns>An anonymous object ready to be passed to <see cref="System.Text.Json.JsonSerializer.Serialize"/>.</returns>
    public static object BuildResultEvent(
        string query,
        IEnumerable<(Citation Citation, Citation.Partition Memory)> memories)
    {
        var orderedMemories = memories
            .OrderByDescending(m => m.Memory.Relevance)
            .ToList();

        var results = orderedMemories.Select(m =>
        {
            var tags = m.Memory.Tags;

            // video_title with content_title fallback
            string? videoTitle = GetTagValue(tags, "video_title")
                ?? GetTagValue(tags, "content_title");

            // channel_name — null when absent (explicit null is the diagnostic signal)
            string? channelName = GetTagValue(tags, "channel_name");

            // timestamp_position from start_time — null when absent
            string? timestampPosition = GetTagValue(tags, "start_time");

            // Truncate chunk text to MaxChunkTextLength chars
            var text = m.Memory.Text;
            if (text != null && text.Length > MaxChunkTextLength)
            {
                text = text[..MaxChunkTextLength] + "...";
            }

            return new
            {
                score = m.Memory.Relevance,
                video_title = videoTitle,
                channel_name = channelName,
                timestamp_position = timestampPosition,
                text,
            };
        }).ToList();

        return new
        {
            @event = "qdrant_results",
            query,
            resultCount = results.Count,
            results,
        };
    }

    /// <summary>
    /// Retrieves the first value for a tag key from a <see cref="TagCollection"/>,
    /// returning <c>null</c> when the key is absent or the value list is empty.
    /// </summary>
    /// <param name="tags">The tag collection to search.</param>
    /// <param name="key">The tag key to look up.</param>
    /// <returns>The first tag value or <c>null</c>.</returns>
    private static string? GetTagValue(TagCollection tags, string key)
    {
        if (tags.TryGetValue(key, out var values))
        {
            return values?.FirstOrDefault();
        }
        return null;
    }
}
