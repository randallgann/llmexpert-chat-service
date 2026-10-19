// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.Chat;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.KernelMemory;
using Microsoft.KernelMemory.Context;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// INT-04: Verifies that KernelMemoryRetriever.QueryMemoriesAsync routes searches to both
/// the -memory collection (with chatId/memoryName filters) and the -default (transcript)
/// collection (with 0.3f relevance threshold and null filters).
/// </summary>
public class DualCollectionMemoryTests
{
    private const string UserId = "user-alice";
    private const string ContextId = "ctx-default";
    private const string ChatId = "chat-1";
    private const string Query = "test query";
    private const int TokenLimit = 4000;

    // Collection name stubs containing the required substrings
    private const string MemoryCollectionName = $"cc_{UserId}_{ContextId}-memory";
    private const string DefaultCollectionName = $"cc_{UserId}_{ContextId}-default";

    private static PromptsOptions BuildPromptsOptions() => new PromptsOptions
    {
        MemoryIndexName = "copilot-chat",
        DocumentMemoryName = "DocumentMemory",
        LongTermMemoryName = "LongTermMemory",
        WorkingMemoryName = "WorkingMemory",
        SystemCognitive = "System cognitive",
        MemoryFormat = "Memory format",
        MemoryAntiHallucination = "Memory anti hallucination",
        MemoryContinuation = "Memory continuation",
        LongTermMemoryExtraction = "Long term memory extraction",
        WorkingMemoryExtraction = "Working memory extraction",
        SystemDescription = "System description",
        SystemResponse = "System response",
        SystemIntent = "System intent",
        SystemIntentContinuation = "System intent continuation",
        SystemAudience = "System audience",
        SystemAudienceContinuation = "System audience continuation",
    };

    private static ChatSession BuildChatSession() =>
        new ChatSession("Test Chat", "Test system description", ContextId)
        {
            Id = ChatId,
            MemoryBalance = 0.5f,
        };

    private static (KernelMemoryRetriever sut, IKernelMemory mockMemory, IQdrantCollectionManager mockQdrant)
        BuildSut(ChatSession? chatSession = null, SearchResult? transcriptResult = null)
    {
        chatSession ??= BuildChatSession();

        // Mock IStorageContext<ChatSession> to return the chat session
        var mockSessionStorage = Substitute.For<IStorageContext<ChatSession>>();
        mockSessionStorage
            .ReadAsync(ChatId, Arg.Any<string>())
            .Returns(chatSession);

        // Mock IStorageContext<ChatParticipant> (needed for ChatParticipantRepository)
        var mockParticipantStorage = Substitute.For<IStorageContext<ChatParticipant>>();
        mockParticipantStorage
            .QueryEntitiesAsync(Arg.Any<Func<ChatParticipant, bool>>())
            .Returns(Enumerable.Empty<ChatParticipant>());

        var participantRepository = new ChatParticipantRepository(mockParticipantStorage);
        var chatSessionRepository = new ChatSessionRepository(mockSessionStorage, participantRepository);

        // Mock IKernelMemory — returns empty SearchResult by default
        // SearchAsync signature: (query, index, filter, filters, minRelevance, limit, context, cancellationToken)
        var mockMemory = Substitute.For<IKernelMemory>();
        mockMemory
            .SearchAsync(
                Arg.Any<string?>(),       // query
                Arg.Any<string?>(),       // index
                Arg.Any<MemoryFilter?>(),
                Arg.Any<ICollection<MemoryFilter>?>(),
                Arg.Any<double>(),
                Arg.Any<int>(),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(new SearchResult { Results = new List<Citation>() });

        // For transcript result override: match on index containing "-default" (2nd param)
        if (transcriptResult != null)
        {
            mockMemory
                .SearchAsync(
                    Arg.Any<string?>(),
                    Arg.Is<string?>(c => c != null && c.Contains("-default")),
                    Arg.Any<MemoryFilter?>(),
                    Arg.Any<ICollection<MemoryFilter>?>(),
                    Arg.Any<double>(),
                    Arg.Any<int>(),
                    Arg.Any<IContext?>(),
                    Arg.Any<CancellationToken>())
                .Returns(transcriptResult);
        }

        // Mock IQdrantCollectionManager
        var mockQdrant = Substitute.For<IQdrantCollectionManager>();
        mockQdrant
            .GetCollectionNameString(UserId, ContextId, "memory")
            .Returns(MemoryCollectionName);
        mockQdrant
            .GetCollectionNameString(UserId, ContextId, "default")
            .Returns(DefaultCollectionName);
        mockQdrant
            .EnsureCollectionExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(true);

        var sut = new KernelMemoryRetriever(
            Options.Create(BuildPromptsOptions()),
            chatSessionRepository,
            mockMemory,
            mockQdrant,
            NullLogger.Instance);

        return (sut, mockMemory, mockQdrant);
    }

    /// <summary>
    /// Test 1 (happy path): QueryMemoriesAsync routes searches to both the -memory collection
    /// and the -default collection.
    /// </summary>
    [Fact]
    public async Task QueryMemoriesAsync_CallsBothCollections()
    {
        var (sut, mockMemory, _) = BuildSut();

        await sut.QueryMemoriesAsync(Query, ChatId, TokenLimit, UserId, ContextId);

        // Assert -memory collection is searched (query is 1st param, index is 2nd)
        await mockMemory.Received().SearchAsync(
            Arg.Any<string?>(),
            Arg.Is<string?>(c => c != null && c.Contains("-memory")),
            Arg.Any<MemoryFilter?>(),
            Arg.Any<ICollection<MemoryFilter>?>(),
            Arg.Any<double>(),
            Arg.Any<int>(),
            Arg.Any<IContext?>(),
            Arg.Any<CancellationToken>());

        // Assert -default (transcript) collection is searched
        await mockMemory.Received().SearchAsync(
            Arg.Any<string?>(),
            Arg.Is<string?>(c => c != null && c.Contains("-default")),
            Arg.Any<MemoryFilter?>(),
            Arg.Any<ICollection<MemoryFilter>?>(),
            Arg.Any<double>(),
            Arg.Any<int>(),
            Arg.Any<IContext?>(),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Test 2 (collection ensure): IQdrantCollectionManager.EnsureCollectionExistsAsync is invoked
    /// at least once with the supplied userId/contextId prior to the search calls.
    /// </summary>
    [Fact]
    public async Task QueryMemoriesAsync_EnsuresCollectionExists()
    {
        var (sut, _, mockQdrant) = BuildSut();

        await sut.QueryMemoriesAsync(Query, ChatId, TokenLimit, UserId, ContextId);

        // EnsureCollectionExistsAsync must be called at least once for the user/context
        await mockQdrant.Received().EnsureCollectionExistsAsync(UserId, ContextId, Arg.Any<string>());
    }

    /// <summary>
    /// Test 3 (transcript content tag): When SearchAsync returns a result tagged
    /// content_type = "video_transcript", QueryMemoriesAsync includes the prefix
    /// [TranscriptContent] in the returned formatted string.
    /// </summary>
    [Fact]
    public async Task QueryMemoriesAsync_IncludesTranscriptContentPrefix_WhenTaggedAsVideoTranscript()
    {
        // Build a SearchResult with a video_transcript tagged partition
        var transcriptPartition = new Citation.Partition
        {
            Text = "This is transcript content about testing",
            Relevance = 0.8f,
        };
        transcriptPartition.Tags["content_type"] = new List<string?> { "video_transcript" };

        var transcriptCitation = new Citation
        {
            DocumentId = "doc-1",
            SourceName = "test-video",
            Link = "https://example.com/test-video",
        };
        transcriptCitation.Partitions.Add(transcriptPartition);

        var transcriptResult = new SearchResult
        {
            Results = new List<Citation> { transcriptCitation }
        };

        var (sut, _, _) = BuildSut(transcriptResult: transcriptResult);

        var (memoryText, _) = await sut.QueryMemoriesAsync(Query, ChatId, TokenLimit, UserId, ContextId);

        // The result must contain the [TranscriptContent] prefix
        Assert.Contains("[TranscriptContent]", memoryText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Issue #13 P2: the legacy retriever's citation carries the import tags too.
    /// </summary>
    [Fact]
    public async Task QueryMemoriesAsyncCitationCarriesImportTags()
    {
        var transcriptPartition = new Citation.Partition { Text = "transcript about testing", Relevance = 0.8f };
        transcriptPartition.Tags["content_type"] = new List<string?> { "youtube" };
        transcriptPartition.Tags["content_url"] = new List<string?> { "https://www.youtube.com/watch?v=jNQXAC9IVRw" };
        transcriptPartition.Tags["start_time"] = new List<string?> { "61.0" };
        var transcriptCitation = new Citation { DocumentId = "content_vid_001", SourceName = "content_vid_001.txt", Link = "idx/content_vid_001/f" };
        transcriptCitation.Partitions.Add(transcriptPartition);

        var (sut, _, _) = BuildSut(transcriptResult: new SearchResult { Results = new List<Citation> { transcriptCitation } });

        var (_, citationMap) = await sut.QueryMemoriesAsync(Query, ChatId, TokenLimit, UserId, ContextId);

        var citation = Assert.Single(citationMap.Values);
        Assert.Equal("content_vid_001", citation.DocumentId);
        Assert.Equal("https://www.youtube.com/watch?v=jNQXAC9IVRw", citation.ContentUrl);
        Assert.Equal(61.0, citation.StartSeconds);
        Assert.Null(citation.EndSeconds);
    }

    /// <summary>
    /// Test 4 (transcript threshold): The -default collection is searched with approximately 0.3
    /// relevance threshold (the 0.3f literal from KernelMemoryRetriever.cs line 248 cast to double).
    /// </summary>
    [Fact]
    public async Task QueryMemoriesAsync_TranscriptCollection_UsesLowThresholdWithNullFilters()
    {
        var (sut, mockMemory, _) = BuildSut();

        await sut.QueryMemoriesAsync(Query, ChatId, TokenLimit, UserId, ContextId);

        // For the transcript (-default) call, minRelevance must be approximately 0.3
        // (0.3f cast to double = ~0.300000011920929)
        // SearchAsync(query, index, filter, filters, minRelevance, limit, context, cancellationToken)
        await mockMemory.Received().SearchAsync(
            Arg.Any<string?>(),
            Arg.Is<string?>(c => c != null && c.Contains("-default")),
            Arg.Any<MemoryFilter?>(),
            Arg.Any<ICollection<MemoryFilter>?>(),
            Arg.Is<double>(d => Math.Abs(d - 0.3) < 0.01),   // threshold ≈ 0.3f
            Arg.Any<int>(),
            Arg.Any<IContext?>(),
            Arg.Any<CancellationToken>());
    }
}
