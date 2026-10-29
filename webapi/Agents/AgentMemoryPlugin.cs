// Copyright (c) Microsoft. All rights reserved.

using System.ComponentModel;
using System.Text.Json;
using CopilotChat.WebApi.Extensions;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.Chat;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Storage;
using Microsoft.Extensions.Options;
using Microsoft.KernelMemory;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Agents;

/// <summary>
/// Plugin that provides memory search capabilities to the ChatCopilotAgent.
/// This wraps the existing KernelMemoryRetriever functionality as a callable tool.
/// </summary>
public class AgentMemoryPlugin
{
    private readonly PromptsOptions _promptOptions;
    private readonly ChatSessionRepository _chatSessionRepository;
    private readonly IKernelMemory _memoryClient;
    private readonly IQdrantCollectionManager _qdrantCollectionManager;
    private readonly ILogger<AgentMemoryPlugin> _logger;
    private readonly List<string> _memoryNames;

    /// <summary>
    /// The citable sources found by this request's searches (the pre-retrieval and any later tool call),
    /// keyed by link. The plugin is scoped per request, so the map is bounded by that request.
    /// </summary>
    public IDictionary<string, CitationSource> LastCitationMap { get; } = new Dictionary<string, CitationSource>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// TC3: the content ids this request's transcript searches are restricted to, or null (unrestricted). Set
    /// by the server (ChatCopilotAgent, from the request's contentIds variable) on this request-scoped
    /// instance, never by the model: SearchMemories has no parameter for it, so whatever arguments a
    /// model-invoked call passes, it is restricted the same way as the automatic search.
    /// </summary>
    private IReadOnlyList<string>? _restrictedContentIds;

    public AgentMemoryPlugin(
        IOptions<PromptsOptions> promptOptions,
        ChatSessionRepository chatSessionRepository,
        IKernelMemory memoryClient,
        IQdrantCollectionManager qdrantCollectionManager,
        ILogger<AgentMemoryPlugin> logger)
    {
        this._promptOptions = promptOptions.Value;
        this._chatSessionRepository = chatSessionRepository;
        this._memoryClient = memoryClient;
        this._qdrantCollectionManager = qdrantCollectionManager;
        this._logger = logger;

        this._memoryNames = new List<string>
        {
            this._promptOptions.DocumentMemoryName,
            this._promptOptions.LongTermMemoryName,
            this._promptOptions.WorkingMemoryName,
            "TranscriptContent"
        };
    }

    /// <summary>
    /// Restrict this request's transcript searches to the given content ids (TC3); null or empty lifts it.
    /// Server-side only: not a kernel function, so the model can neither call it nor see it.
    /// </summary>
    public void RestrictTranscriptSearch(IReadOnlyCollection<string>? contentIds)
    {
        this._restrictedContentIds = contentIds is { Count: > 0 } ? contentIds.ToList() : null;
    }

    /// <summary>
    /// Search memories for relevant information based on the user's query.
    /// The agent should call this tool when it needs context from previous conversations,
    /// documents, or transcript content to answer the user's question.
    /// </summary>
    /// <param name="query">The search query - what information are you looking for?</param>
    /// <param name="chatId">The chat session ID to search within.</param>
    /// <param name="userId">The user ID for user-specific collections.</param>
    /// <param name="contextId">The context ID (e.g., channel ID) for context-specific collections.</param>
    /// <returns>Relevant memories as formatted text, or empty string if no relevant memories found.</returns>
    [KernelFunction("SearchMemories")]
    [Description("Search for relevant memories, documents, and transcript content. Use this when you need context from previous conversations, uploaded documents, or video transcripts to answer the user's question.")]
    public async Task<string> SearchMemoriesAsync(
        [Description("The search query - describe what information you're looking for")] string query,
        [Description("The chat session ID")] string chatId,
        [Description("The user ID")] string userId,
        [Description("The context ID (channel/context identifier)")] string contextId = "default")
    {
        this._logger.LogInformation(
            "AgentMemoryPlugin.SearchMemoriesAsync called with query: '{Query}', chatId: {ChatId}, userId: {UserId}, contextId: {ContextId}",
            query, chatId, userId, contextId);

        try
        {
            ChatSession? chatSession = null;
            if (!await this._chatSessionRepository.TryFindByIdAsync(chatId, callback: v => chatSession = v))
            {
                this._logger.LogWarning("Chat session {ChatId} not found", chatId);
                return string.Empty;
            }

            // Use provided contextId, or get from chat session
            if (string.IsNullOrEmpty(contextId))
            {
                contextId = chatSession?.ContextId ?? "default";
            }

            var relevantMemories = new List<(Citation Citation, Citation.Partition Memory)>();

            // Search across all memory types
            var tasks = new List<Task>();
            foreach (var memoryName in this._memoryNames)
            {
                tasks.Add(this.SearchMemoryTypeAsync(memoryName, relevantMemories, chatSession!, userId, contextId, query, chatId));
            }

            // Search transcript collection
            if (!string.IsNullOrEmpty(userId))
            {
                tasks.Add(this.SearchTranscriptCollectionAsync(relevantMemories, userId, contextId, query));
            }

            await Task.WhenAll(tasks);

            // DIAG-03: Emit one structured result-set log line after all parallel searches complete.
            // Guarded by IsEnabled to avoid JSON allocation overhead when debug logging is off.
            if (this._logger.IsEnabled(LogLevel.Debug))
            {
                var resultEvent = QdrantDiagnostics.BuildResultEvent(query, relevantMemories);
                this._logger.LogDebug("QDRANT_RESULTS {Event}", JsonSerializer.Serialize(resultEvent));
            }

            if (relevantMemories.Count == 0)
            {
                this._logger.LogInformation("No relevant memories found for query: '{Query}'", query);
                return string.Empty;
            }

            // Process and format memories
            var (formattedMemories, citationMap) = this.ProcessAndFormatMemories(relevantMemories, chatSession!);
            foreach (var (link, citation) in citationMap)
            {
                this.LastCitationMap.TryAdd(link, citation);
            }

            this._logger.LogInformation(
                "Found {Count} relevant memories for query: '{Query}'",
                relevantMemories.Count, query);

            return formattedMemories;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error searching memories for query: '{Query}'", query);
            return string.Empty;
        }
    }

    /// <summary>
    /// Get the current date and time. Useful for time-sensitive queries.
    /// </summary>
    [KernelFunction("GetCurrentDateTime")]
    [Description("Get the current date and time. Use this when the user asks about current time or when you need to provide time-sensitive information.")]
    public string GetCurrentDateTime()
    {
        return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz");
    }

    private async Task SearchMemoryTypeAsync(
        string memoryName,
        List<(Citation, Citation.Partition)> relevantMemories,
        ChatSession chatSession,
        string userId,
        string contextId,
        string query,
        string chatId)
    {
        try
        {
            string collectionName = this._promptOptions.MemoryIndexName;

            if (!string.IsNullOrEmpty(userId))
            {
                collectionName = this._qdrantCollectionManager.GetCollectionNameString(userId, contextId, "memory");
                await this._qdrantCollectionManager.EnsureCollectionExistsAsync(userId, contextId, "memory");
            }

            var relevanceThreshold = this.CalculateRelevanceThreshold(memoryName, chatSession.MemoryBalance);
            var filters = new { chatId, memoryName };

            // DIAG-02: Emit one structured query log line at Debug level (site A — memory collection).
            this._logger.LogDebug("QDRANT_QUERY {Event}", JsonSerializer.Serialize(
                QdrantDiagnostics.BuildQueryEvent(collectionName, query, relevanceThreshold, -1, filters)));

            // The collection is already resolved and ensured above, so (like KernelMemoryRetriever) the
            // extension is not handed the collection manager to resolve the same name again.
            var searchResult = await this._memoryClient.SearchMemoryAsync(
                collectionName,
                query,
                relevanceThreshold,
                chatId,
                memoryName);

            lock (relevantMemories)
            {
                foreach (var result in searchResult.Results.SelectMany(c => c.Partitions.Select(p => (c, p))))
                {
                    relevantMemories.Add(result);
                }
            }
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "Error searching memory type {MemoryName}", memoryName);
        }
    }

    private async Task SearchTranscriptCollectionAsync(
        List<(Citation, Citation.Partition)> relevantMemories,
        string userId,
        string contextId,
        string query)
    {
        try
        {
            string collectionName = this._qdrantCollectionManager.GetCollectionNameString(userId, contextId, "default");
            await this._qdrantCollectionManager.EnsureCollectionExistsAsync(userId, contextId, "default");

            // For transcript collection, we search without chatId/memoryName filters
            // Use SearchAsync directly since extension method requires chatId
            const float transcriptRelevanceThreshold = 0.3f; // lower threshold for transcript content

            // TC3: a restricted request searches only passages tagged with one of its content ids, at the same
            // threshold and limit: one content_id filter per id in `filters`, ORed, and no `filter` (an empty
            // one beside them would be ORed in and match everything). Unrestricted, today's empty filter.
            var restriction = this._restrictedContentIds;
            MemoryFilter? filter = restriction is null ? new MemoryFilter() : null;
            List<MemoryFilter>? filters = restriction is null ? null : ContentIdFilter.BuildAgentFilters(restriction);
            if (restriction is not null && this._logger.IsEnabled(LogLevel.Information))
            {
                this._logger.LogInformation(
                    "Restricting the transcript search of {CollectionName} to {ContentIdCount} content ids",
                    collectionName, restriction.Count);
            }

            // DIAG-02: Emit one structured query log line at Debug level (site B — transcript/default collection).
            this._logger.LogDebug("QDRANT_QUERY {Event}", JsonSerializer.Serialize(
                QdrantDiagnostics.BuildQueryEvent(collectionName, query, transcriptRelevanceThreshold, -1, null)));

            var searchResult = await this._memoryClient.SearchAsync(
                query,
                collectionName,
                filter,
                filters,
                transcriptRelevanceThreshold,  // minRelevance - lower threshold for transcript content
                -1,    // resultCount - no limit
                default);

            lock (relevantMemories)
            {
                foreach (var result in searchResult.Results.SelectMany(c => c.Partitions.Select(p => (c, p))))
                {
                    relevantMemories.Add(result);
                }
            }
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "Error searching transcript collection");
        }
    }

    private (string, IDictionary<string, CitationSource>) ProcessAndFormatMemories(
        List<(Citation Citation, Citation.Partition Memory)> relevantMemories,
        ChatSession chatSession)
    {
        var memoryMap = new Dictionary<string, List<(string, CitationSource)>>(StringComparer.OrdinalIgnoreCase);
        var citationMap = new Dictionary<string, CitationSource>(StringComparer.OrdinalIgnoreCase);
        int tokenBudget = 4000; // Reasonable default for memory context

        foreach (var result in relevantMemories.OrderByDescending(m => m.Memory.Relevance))
        {
            var tokenCount = EstimateTokenCount(result.Memory.Text);
            if (tokenBudget - tokenCount <= 0)
            {
                break;
            }

            string? memoryName = null;

            if (result.Memory.Tags.TryGetValue(MemoryTags.TagMemory, out var tag) && tag.Count > 0)
            {
                memoryName = tag.Single()!;
            }
            else if (result.Memory.Tags.TryGetValue("content_type", out var contentTypeTag) &&
                     contentTypeTag.Count > 0 && TranscriptContentTypes.IsTranscriptContent(contentTypeTag.Single()))
            {
                memoryName = "TranscriptContent";
            }

            if (!string.IsNullOrEmpty(memoryName) && this._memoryNames.Contains(memoryName))
            {
                var citationSource = CitationSource.FromKernelMemoryCitation(result.Citation, result.Memory);

                if (!memoryMap.TryGetValue(memoryName, out var memories))
                {
                    memories = new List<(string, CitationSource)>();
                    memoryMap.Add(memoryName, memories);
                }

                memories.Add((result.Memory.Text, citationSource));
                tokenBudget -= tokenCount;

                if (memoryName == this._promptOptions.DocumentMemoryName || memoryName == "TranscriptContent")
                {
                    citationMap.TryAdd(result.Citation.Link, citationSource);
                }
            }
        }

        // Format the memories
        var builder = new System.Text.StringBuilder();

        foreach (var memoryName in this._promptOptions.MemoryMap.Keys)
        {
            if (memoryMap.TryGetValue(memoryName, out var memories))
            {
                foreach ((var memoryContent, _) in memories)
                {
                    if (builder.Length == 0)
                    {
                        builder.AppendLine("Relevant context from past conversations and memories:");
                    }
                    builder.AppendLine($"[{memoryName}] {memoryContent}");
                }
            }
        }

        if (memoryMap.TryGetValue("TranscriptContent", out var transcriptMemories))
        {
            foreach ((var memoryContent, _) in transcriptMemories)
            {
                if (builder.Length == 0)
                {
                    builder.AppendLine("Relevant context from past conversations and memories:");
                }
                builder.AppendLine($"[TranscriptContent] {memoryContent}");
            }
        }

        if (memoryMap.TryGetValue(this._promptOptions.DocumentMemoryName, out var docMemories) && docMemories.Count > 0)
        {
            builder.AppendLine("\nRelevant document snippets (cite the document link when referencing):");
            foreach ((var memoryContent, var citation) in docMemories)
            {
                builder.AppendLine($"Document: {citation.SourceName} (Link: {citation.Link})");
                builder.AppendLine($"Content: {memoryContent}");
            }
        }

        return (builder.ToString(), citationMap);
    }

    private float CalculateRelevanceThreshold(string memoryName, float memoryBalance)
    {
        var upper = this._promptOptions.KernelMemoryRelevanceUpper;
        var lower = this._promptOptions.KernelMemoryRelevanceLower;

        if (memoryBalance < 0.0 || memoryBalance > 1.0)
        {
            memoryBalance = 0.5f;
        }

        if (memoryName == this._promptOptions.LongTermMemoryName)
        {
            return (lower - upper) * memoryBalance + upper;
        }
        else if (memoryName == this._promptOptions.WorkingMemoryName)
        {
            return (upper - lower) * memoryBalance + lower;
        }
        else if (memoryName == this._promptOptions.DocumentMemoryName || memoryName == "TranscriptContent")
        {
            return this._promptOptions.DocumentMemoryMinRelevance;
        }

        return 0.7f;
    }

    private static int EstimateTokenCount(string text)
    {
        // Rough estimation: ~4 characters per token
        return text.Length / 4;
    }
}
