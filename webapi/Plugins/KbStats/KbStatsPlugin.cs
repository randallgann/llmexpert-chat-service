// Copyright (c) Microsoft. All rights reserved.

using System.ComponentModel;
using CopilotChat.WebApi.Services.KbStatsBackend;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Plugins.KbStats;

/// <summary>
/// Semantic Kernel plugin that answers knowledge-base catalog questions
/// (count, title lookup, recency) from rag-widget Postgres via the IKbStatsBackend abstraction.
/// LLM invokes these functions automatically via FunctionChoiceBehavior.Auto() (D-03).
/// Functions are scoped to the chat's (userId, contextId) — never global (D-05).
/// </summary>
public class KbStatsPlugin
{
    private readonly IKbStatsBackend _backend;
    private readonly ILogger<KbStatsPlugin> _logger;

    /// <summary>
    /// Initializes a new instance of KbStatsPlugin.
    /// </summary>
    /// <param name="backend">The active knowledge-base stats backend (Postgres, D-01).</param>
    /// <param name="logger">The logger.</param>
    public KbStatsPlugin(IKbStatsBackend backend, ILogger<KbStatsPlugin> logger)
    {
        this._backend = backend;
        this._logger = logger;
    }

    /// <summary>
    /// Get the number of videos or transcripts in this knowledge base.
    /// </summary>
    [KernelFunction("GetVideoCount")]
    [Description("Get the number of videos or transcripts available in this knowledge base. " +
                 "Use this when the user asks 'how many videos do you have?', 'how many transcripts?', " +
                 "'what is your content count?', 'how many items are in your library?', " +
                 "or similar questions about knowledge base size or content count.")]
    public async Task<string> GetVideoCountAsync(
        [Description("The user ID (tenant identifier) — use the userId of the current chat session")] string userId,
        [Description("The context ID identifying which knowledge base to query — use the contextId of the current chat session (channel, folder slug, or widget identifier)")] string contextId)
    {
        this._logger.LogInformation(
            "KbStatsPlugin.GetVideoCountAsync userId={UserId} contextId={ContextId}", userId, contextId);
        try
        {
            var count = await this._backend.GetVideoCountAsync(userId, contextId);
            return count >= 0
                ? $"There are {count} videos/transcripts available in this knowledge base."
                : "Unable to retrieve video count at this time. Please try again later.";
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error in KbStatsPlugin.GetVideoCountAsync userId={UserId} contextId={ContextId}", userId, contextId);
            return "Unable to retrieve video count at this time. Please try again later.";
        }
    }

    /// <summary>
    /// Search for videos by title keyword.
    /// </summary>
    [KernelFunction("FindVideoByTitle")]
    [Description("Search for videos or transcripts by title using keyword matching. " +
                 "Use this when the user asks 'do you have a video called X?', 'is there a video about X?', " +
                 "'find me a video on X', 'do you have anything about X?', " +
                 "or similar title-lookup questions. Returns matched titles or a clear negative if none found.")]
    public async Task<string> FindVideoByTitleAsync(
        [Description("The user ID (tenant identifier) — use the userId of the current chat session")] string userId,
        [Description("The context ID identifying which knowledge base to query — use the contextId of the current chat session")] string contextId,
        [Description("The title keyword or phrase to search for (case-insensitive substring match)")] string titleQuery)
    {
        this._logger.LogInformation(
            "KbStatsPlugin.FindVideoByTitleAsync userId={UserId} contextId={ContextId} titleQuery={TitleQuery}",
            userId, contextId, titleQuery);
        try
        {
            var results = await this._backend.FindVideoByTitleAsync(userId, contextId, titleQuery);
            if (results.Count == 0)
            {
                return $"No videos found matching '{titleQuery}' in this knowledge base.";
            }
            var titles = string.Join("; ", results.Select(r => $"'{r}'"));
            return $"Found {results.Count} video(s) matching '{titleQuery}': {titles}.";
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error in KbStatsPlugin.FindVideoByTitleAsync userId={UserId} contextId={ContextId} titleQuery={TitleQuery}", userId, contextId, titleQuery);
            return $"Unable to search for videos matching '{titleQuery}' at this time. Please try again later.";
        }
    }

    /// <summary>
    /// Get the most recently published or added videos.
    /// </summary>
    [KernelFunction("GetRecentVideos")]
    [Description("Get the most recently added or published videos in this knowledge base. " +
                 "Use this when the user asks 'what is the most recent video?', 'what was added this month?', " +
                 "'what is the newest video?', 'what was added recently?', 'show me the latest videos', " +
                 "or similar recency questions. " +
                 "Use recencyType='published' for most recently published videos (by publication date), " +
                 "or recencyType='added' for most recently added to the library (by library add date).")]
    public async Task<string> GetRecentVideosAsync(
        [Description("The user ID (tenant identifier) — use the userId of the current chat session")] string userId,
        [Description("The context ID identifying which knowledge base to query — use the contextId of the current chat session")] string contextId,
        [Description("Recency type: 'published' to sort by Video.publishedAt (original publication date), 'added' to sort by library createdAt (when it was added to the library)")] string recencyType = "published",
        [Description("Number of recent videos to return (default 3, max recommended 10)")] int limit = 3)
    {
        this._logger.LogInformation(
            "KbStatsPlugin.GetRecentVideosAsync userId={UserId} contextId={ContextId} recencyType={RecencyType} limit={Limit}",
            userId, contextId, recencyType, limit);
        try
        {
            var results = await this._backend.GetRecentVideosAsync(userId, contextId, recencyType, limit);
            if (results.Count == 0)
            {
                return "No videos found in this knowledge base.";
            }
            var items = results.Select(r => $"'{r.Title}' ({r.Date:yyyy-MM-dd})");
            return $"Most recent {recencyType} videos ({results.Count} result(s)): {string.Join("; ", items)}.";
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error in KbStatsPlugin.GetRecentVideosAsync userId={UserId} contextId={ContextId}", userId, contextId);
            return "Unable to retrieve recent videos at this time. Please try again later.";
        }
    }
}
