// Copyright (c) Microsoft. All rights reserved.

using System.ComponentModel;
using System.Text;
using System.Text.Json;
using CopilotChat.WebApi.Extensions;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.Utils;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.KernelMemory;

namespace CopilotChat.WebApi.Plugins.Chat;

/// <summary>
/// This class provides the functions to query kernel memory.
/// </summary>
public class KernelMemoryRetriever
{
    private readonly PromptsOptions _promptOptions;

    private readonly ChatSessionRepository _chatSessionRepository;

    private readonly IKernelMemory _memoryClient;

    private readonly List<string> _memoryNames;

    /// <summary>
    /// High level logger.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// Qdrant collection manager for user-specific collections.
    /// </summary>
    private readonly IQdrantCollectionManager _qdrantCollectionManager;

    /// <summary>
    /// Create a new instance of KernelMemoryRetriever.
    /// </summary>
    public KernelMemoryRetriever(
        IOptions<PromptsOptions> promptOptions,
        ChatSessionRepository chatSessionRepository,
        IKernelMemory memoryClient,
        IQdrantCollectionManager qdrantCollectionManager,
        ILogger logger)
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
            "TranscriptContent" // Special memory type for transcript data
        };
    }

    /// <summary>
    /// Query relevant memories based on the query.
    /// </summary>
    /// <returns>A string containing the relevant memories.</returns>
    public async Task<(string, IDictionary<string, CitationSource>)> QueryMemoriesAsync(
        [Description("Query to match.")] string query,
        [Description("Chat ID to query history from")]
        string chatId,
        [Description("Maximum number of tokens")]
        int tokenLimit,
        [Description("User ID for the specific user")]
        string userId = "",
        [Description("Context ID for the specific context")]
        string contextId = "",
        [Description("Content ids the transcript search is restricted to (TC3); null searches every transcript")]
        IReadOnlyCollection<string>? contentIds = null)
    {
        ChatSession? chatSession = null;
        if (!await this._chatSessionRepository.TryFindByIdAsync(chatId, callback: v => chatSession = v))
        {
            throw new ArgumentException($"Chat session {chatId} not found.");
        }

        // Use provided contextId, or get from chat session, or default to "default"
        if (string.IsNullOrEmpty(contextId))
        {
            contextId = chatSession?.ContextId ?? "default";
            this._logger.LogInformation("QueryMemoriesAsync: Using chat session contextId: {ContextId}", contextId);
        }
        else
        {
            this._logger.LogInformation("QueryMemoriesAsync: Using provided contextId: {ContextId}", contextId);
        }

        var remainingToken = tokenLimit;

        // Search for relevant memories.
        List<(Citation Citation, Citation.Partition Memory)> relevantMemories = new();
        List<Task> tasks = new();

        // Search semantic memory collections (WorkingMemory, LongTermMemory, DocumentMemory)
        foreach (var memoryName in this._memoryNames)
        {
            tasks.Add(SearchMemoryAsync(memoryName));
        }

        // Additionally search the transcript/default collection for user-specific content
        if (!string.IsNullOrEmpty(userId))
        {
            tasks.Add(SearchTranscriptCollectionAsync());
        }

        // Global document memory. - There is no longer a global document memory
        // tasks.Add(SearchMemoryAsync(this._promptOptions.DocumentMemoryName, isGlobalMemory: true));
        // Wait for all tasks to complete.
        await Task.WhenAll(tasks);

        // DIAG-03: Emit one structured result-set log line after all parallel searches complete.
        // Guarded by IsEnabled to avoid JSON allocation overhead when debug logging is off.
        if (this._logger.IsEnabled(LogLevel.Debug))
        {
            var resultEvent = QdrantDiagnostics.BuildResultEvent(query, relevantMemories);
            this._logger.LogDebug("QDRANT_RESULTS {Event}", System.Text.Json.JsonSerializer.Serialize(resultEvent));
        }

        var builderMemory = new StringBuilder();
        IDictionary<string, CitationSource> citationMap = new Dictionary<string, CitationSource>(StringComparer.OrdinalIgnoreCase);

        if (relevantMemories.Count > 0)
        {
            (var memoryMap, citationMap) = ProcessMemories();
            FormatMemories();
            FormatSnippets();

            // <summary>
            // Format long term and working memories, and transcript content.
            // </summary>
            void FormatMemories()
            {
                // Format standard memories from MemoryMap
                foreach (var memoryName in this._promptOptions.MemoryMap.Keys)
                {
                    if (memoryMap.TryGetValue(memoryName, out var memories))
                    {
                        foreach ((var memoryContent, _) in memories)
                        {
                            if (builderMemory.Length == 0)
                            {
                                builderMemory.Append("Past memories (format: [memory type] <label>: <details>):\n");
                            }

                            var memoryText = $"[{memoryName}] {memoryContent}\n";
                            builderMemory.Append(memoryText);
                        }
                    }
                }

                // Format transcript content separately
                if (memoryMap.TryGetValue("TranscriptContent", out var transcriptMemories))
                {
                    foreach ((var memoryContent, _) in transcriptMemories)
                    {
                        if (builderMemory.Length == 0)
                        {
                            builderMemory.Append("Past memories (format: [memory type] <label>: <details>):\n");
                        }

                        var memoryText = $"[TranscriptContent] {memoryContent}\n";
                        builderMemory.Append(memoryText);
                    }
                }
            }

            // <summary>
            // Format document snippets.
            // </summary>
            void FormatSnippets()
            {
                if (!memoryMap.TryGetValue(this._promptOptions.DocumentMemoryName, out var memories) || memories.Count == 0)
                {
                    return;
                }

                builderMemory.Append(
                    "User has also shared some document snippets.\n" +
                    "Quote the document link in square brackets at the end of each sentence that refers to the snippet in your response.\n");

                foreach ((var memoryContent, var citation) in memories)
                {
                    var memoryText = $"Document name: {citation.SourceName}\nDocument link: {citation.Link}.\n[CONTENT START]\n{memoryContent}\n[CONTENT END]\n";
                    builderMemory.Append(memoryText);
                }
            }
        }

        return (builderMemory.Length == 0 ? string.Empty : builderMemory.ToString(), citationMap);

        // <summary>
        // Search the memory for relevant memories by memory name.
        // </summary>
        async Task SearchMemoryAsync(string memoryName, bool isGlobalMemory = false)
        {
            // Use user-specific collection if this is not a global memory and we have valid user ID
            string collectionName = this._promptOptions.MemoryIndexName;

            if (!isGlobalMemory && !string.IsNullOrEmpty(userId))
            {
                // Get the user-specific collection name and ensure it exists
                collectionName = this._qdrantCollectionManager.GetCollectionNameString(userId, contextId, "memory");
                await this._qdrantCollectionManager.EnsureCollectionExistsAsync(userId, contextId, "memory");

                this._logger.LogInformation(
                    "Using user-specific collection {CollectionName} for user {UserId} with context {ContextId}",
                    collectionName, userId, contextId);
            }

            var relevanceThresholdA = this.CalculateRelevanceThreshold(memoryName, chatSession!.MemoryBalance);
            var filtersA = new { chatId = isGlobalMemory ? DocumentMemoryOptions.GlobalDocumentChatId.ToString() : chatId, memoryName };

            // DIAG-02: Emit one structured query log line at Debug level (site A — memory collection).
            this._logger.LogDebug("QDRANT_QUERY {Event}", System.Text.Json.JsonSerializer.Serialize(
                QdrantDiagnostics.BuildQueryEvent(collectionName, query, relevanceThresholdA, -1, filtersA)));

            var searchResult =
                await this._memoryClient.SearchMemoryAsync(
                    collectionName,
                    query,
                    relevanceThresholdA,
                    isGlobalMemory ? DocumentMemoryOptions.GlobalDocumentChatId.ToString() : chatId,
                    memoryName);

            this._logger.LogInformation(
                "Search results for collection {CollectionName}, query: '{Query}', memoryName: '{MemoryName}': {ResultCount} results",
                collectionName, query, memoryName, searchResult.Results.Count);

            foreach (var result in searchResult.Results.SelectMany(c => c.Partitions.Select(p => (c, p))))
            {
                relevantMemories.Add(result);
            }
        }

        // <summary>
        // Search the transcript/default collection for content.
        // This searches the collection where transcript data is stored.
        // </summary>
        async Task SearchTranscriptCollectionAsync()
        {
            // Get the transcript collection name (default type)
            string collectionName = this._qdrantCollectionManager.GetCollectionNameString(userId, contextId, "default");
            await this._qdrantCollectionManager.EnsureCollectionExistsAsync(userId, contextId, "default");

            this._logger.LogInformation(
                "Searching transcript collection {CollectionName} for user {UserId} with context {ContextId}",
                collectionName, userId, contextId);

            // Use a lower relevance threshold for transcript content to be more permissive
            // Don't filter by chatId or memoryName since transcript content has different tag structure
            const float transcriptRelevanceThreshold = 0.3f; // More permissive than DocumentMemoryMinRelevance (0.66)

            // DIAG-02: Emit one structured query log line at Debug level (site B — transcript/default collection).
            this._logger.LogDebug("QDRANT_QUERY {Event}", System.Text.Json.JsonSerializer.Serialize(
                QdrantDiagnostics.BuildQueryEvent(collectionName, query, transcriptRelevanceThreshold, -1, null)));

            SearchResult searchResult;
            if (contentIds is { Count: > 0 })
            {
                // TC3: only passages tagged with one of these content ids, at the same threshold and limit.
                if (this._logger.IsEnabled(LogLevel.Information))
                {
                    this._logger.LogInformation(
                        "Restricting the transcript search of {CollectionName} to {ContentIdCount} content ids",
                        collectionName, contentIds.Count);
                }
                searchResult = await this._memoryClient.SearchAsync(
                    query,
                    collectionName,
                    filter: null,
                    filters: ContentIdFilter.BuildFilters(contentIds),
                    minRelevance: transcriptRelevanceThreshold,
                    limit: -1);
            }
            else
            {
                searchResult =
                    await this._memoryClient.SearchMemoryAsync(
                        collectionName,
                        query,
                        transcriptRelevanceThreshold,
                        null, // Don't filter by document ID for transcript content
                        null); // Don't filter by memory name for transcript content
            }

            this._logger.LogInformation(
                "Search results for transcript collection {CollectionName}, query: '{Query}': {ResultCount} results",
                collectionName, query, searchResult.Results.Count);

            foreach (var result in searchResult.Results.SelectMany(c => c.Partitions.Select(p => (c, p))))
            {
                relevantMemories.Add(result);
            }
        }

        // <summary>
        // Process the relevant memories and return a map of memories with citations for each memory name.
        // </summary>
        // <returns>A map of memories for each memory name and a map of citations for documents.</returns>
        (IDictionary<string, List<(string, CitationSource)>>, IDictionary<string, CitationSource>) ProcessMemories()
        {
            var memoryMap = new Dictionary<string, List<(string, CitationSource)>>(StringComparer.OrdinalIgnoreCase);
            var citationMap = new Dictionary<string, CitationSource>(StringComparer.OrdinalIgnoreCase);

            foreach (var result in relevantMemories.OrderByDescending(m => m.Memory.Relevance))
            {
                var tokenCount = TokenUtils.TokenCount(result.Memory.Text);
                if (remainingToken - tokenCount > 0)
                {
                    string? memoryName = null;

                    // Check if this is a memory with TagMemory (semantic memories)
                    if (result.Memory.Tags.TryGetValue(MemoryTags.TagMemory, out var tag) && tag.Count > 0)
                    {
                        memoryName = tag.Single()!;
                    }
                    // Check if this is transcript content (has content_type tag)
                    else if (result.Memory.Tags.TryGetValue("content_type", out var contentTypeTag) &&
                             contentTypeTag.Count > 0 && TranscriptContentTypes.IsTranscriptContent(contentTypeTag.Single()))
                    {
                        memoryName = "TranscriptContent";
                    }

                    if (!string.IsNullOrEmpty(memoryName))
                    {
                        var citationSource = CitationSource.FromKernelMemoryCitation(result.Citation, result.Memory);

                        if (this._memoryNames.Contains(memoryName))
                        {
                            if (!memoryMap.TryGetValue(memoryName, out var memories))
                            {
                                memories = new List<(string, CitationSource)>();
                                memoryMap.Add(memoryName, memories);
                            }

                            memories.Add((result.Memory.Text, citationSource));
                            remainingToken -= tokenCount;
                        }

                        // Documents and transcript content will have citations.
                        if (memoryName == this._promptOptions.DocumentMemoryName || memoryName == "TranscriptContent")
                        {
                            citationMap.TryAdd(result.Citation.Link, citationSource);
                        }
                    }
                }
                else
                {
                    break;
                }
            }

            return (memoryMap, citationMap);
        }
    }

    #region Private

    /// <summary>
    /// Calculates the relevance threshold for the memory.
    /// The relevance threshold is a function of the memory balance.
    /// The memory balance is a value between 0 and 1, where 0 means maximum focus on
    /// working term memory (by minimizing the relevance threshold for working memory
    /// and maximizing the relevance threshold for long term memory), and 1 means
    /// maximum focus on long term memory (by minimizing the relevance threshold for
    /// long term memory and maximizing the relevance threshold for working memory).
    /// The memory balance controls two 1st degree polynomials defined by the lower
    /// and upper bounds, one for long term memory and one for working memory.
    /// The relevance threshold is the value of the polynomial at the memory balance.
    /// </summary>
    /// <param name="memoryName">The name of the memory.</param>
    /// <param name="memoryBalance">The balance between long term memory and working term memory.</param>
    /// <returns></returns>
    /// <exception cref="ArgumentException">Thrown when the memory name is invalid.</exception>
    private float CalculateRelevanceThreshold(string memoryName, float memoryBalance)
    {
        var upper = this._promptOptions.KernelMemoryRelevanceUpper;
        var lower = this._promptOptions.KernelMemoryRelevanceLower;

        if (memoryBalance < 0.0 || memoryBalance > 1.0)
        {
            throw new ArgumentException($"Invalid memory balance: {memoryBalance}");
        }

        if (memoryName == this._promptOptions.LongTermMemoryName)
        {
            return (lower - upper) * memoryBalance + upper;
        }
        else if (memoryName == this._promptOptions.WorkingMemoryName)
        {
            return (upper - lower) * memoryBalance + lower;
        }
        else if (memoryName == this._promptOptions.DocumentMemoryName)
        {
            return this._promptOptions.DocumentMemoryMinRelevance;
        }
        else if (memoryName == "TranscriptContent")
        {
            return this._promptOptions.DocumentMemoryMinRelevance;
        }
        else
        {
            throw new ArgumentException($"Invalid memory name: {memoryName}");
        }
    }

    # endregion
}
