// Copyright (c) Microsoft. All rights reserved.

// Issue #2 — keyed-path citations.
//
// On the agent path memory is retrieved with the server-trusted ids before the model runs, so a
// turn cites its transcript sources even when the model never calls Memory.SearchMemories.
// T1 (CitationsPersist…): citations persist without a tool call.
// T2 (EmptyOrThrowingSearch…): an empty or throwing search still answers, with no citations.
// T3 (RetrievedContext…, NothingRetrieved…): the retrieved context reaches the model; with nothing retrieved the instructions are unchanged.
// T4 (CitationMap…, SameLinkTwice…): AgentMemoryPlugin.LastCitationMap accumulates across the request's searches.

#pragma warning disable SKEXP0110 // ChatCompletionAgent is for evaluation purposes only

using System.Runtime.CompilerServices;
using CopilotChat.WebApi.Agents;
using CopilotChat.WebApi.Hubs;
using CopilotChat.WebApi.Models.Kernel;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.KbStats;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Services.KbStatsBackend;
using CopilotChat.WebApi.Storage;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.KernelMemory;
using Microsoft.KernelMemory.Context;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

#pragma warning disable IDE0130 // Same namespace as the other tests in this project.
namespace CopilotChat.IntegrationTests;
#pragma warning restore IDE0130

public class AgentPreRetrievalTests
{
    private const string UserId = "user-alice";
    private const string ContextId = "ctx-1";
    private const string ChatId = "chat-1";
    private const string SystemDescription = "Test system description";
    private const string KnowledgeCutoff = "Saturday, January 1, 2022";
    private const string TranscriptText = "The elephants have really, really, really long trunks.";
    private const string Answer = "The video shows elephants at the zoo.";

    private static PromptsOptions BuildPromptsOptions() => new()
    {
        CompletionTokenLimit = 4096,
        ResponseTokenLimit = 1024,
        FunctionCallingTokenLimit = 512,
        MemoryIndexName = "copilot-chat",
        DocumentMemoryName = "DocumentMemory",
        LongTermMemoryName = "LongTermMemory",
        WorkingMemoryName = "WorkingMemory",
        KnowledgeCutoffDate = KnowledgeCutoff,
    };

    private static ChatSession BuildChatSession() =>
        new("Test Chat", SystemDescription, ContextId) { Id = ChatId, MemoryBalance = 0.5f };

    /// <summary>One transcript citation (one partition tagged content_type=youtube), as an import writes it.</summary>
    private static SearchResult TranscriptResult(string link = "https://www.youtube.com/watch?v=jNQXAC9IVRw", float relevance = 0.8f)
    {
        Citation.Partition partition = new() { Text = TranscriptText, Relevance = relevance };
        partition.Tags["content_type"] = new List<string?> { "youtube" };
        partition.Tags["content_id"] = new List<string?> { "6f1c0d2e-4b7a-4c1e-9a1b-2d3e4f5a6b7c" };
        partition.Tags["content_title"] = new List<string?> { "Me at the zoo" };
        partition.Tags["content_url"] = new List<string?> { link };
        partition.Tags["start_time"] = new List<string?> { "12.3" };
        partition.Tags["end_time"] = new List<string?> { "18.0" };
        Citation citation = new()
        {
            DocumentId = "doc-1",
            SourceName = "Me at the zoo",
            SourceContentType = "text/plain",
            Link = link,
        };
        citation.Partitions.Add(partition);
        return new SearchResult { Results = new List<Citation> { citation } };
    }

    private static IKernelMemory BuildMemory(SearchResult? transcriptResult = null, bool throws = false)
    {
        var memory = Substitute.For<IKernelMemory>();
        if (throws)
        {
            memory
                .SearchAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<MemoryFilter?>(), Arg.Any<ICollection<MemoryFilter>?>(),
                    Arg.Any<double>(), Arg.Any<int>(), Arg.Any<IContext?>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new InvalidOperationException("qdrant unavailable"));
            return memory;
        }

        memory
            .SearchAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<MemoryFilter?>(), Arg.Any<ICollection<MemoryFilter>?>(),
                Arg.Any<double>(), Arg.Any<int>(), Arg.Any<IContext?>(), Arg.Any<CancellationToken>())
            .Returns(new SearchResult { Results = new List<Citation>() });
        if (transcriptResult != null)
        {
            memory
                .SearchAsync(Arg.Any<string>(), Arg.Is<string?>(c => c != null && c.EndsWith("-default")), Arg.Any<MemoryFilter?>(),
                    Arg.Any<ICollection<MemoryFilter>?>(), Arg.Any<double>(), Arg.Any<int>(), Arg.Any<IContext?>(), Arg.Any<CancellationToken>())
                .Returns(transcriptResult);
        }

        return memory;
    }

    private static IQdrantCollectionManager BuildQdrant()
    {
        var qdrant = Substitute.For<IQdrantCollectionManager>();
        qdrant.GetCollectionNameString(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(ci => $"cc-{ci.ArgAt<string>(0)}-{ci.ArgAt<string>(1)}-{ci.ArgAt<string>(2)}");
        qdrant.EnsureCollectionExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        return qdrant;
    }

    private static ChatSessionRepository BuildSessionRepository()
    {
        var sessionStorage = Substitute.For<IStorageContext<ChatSession>>();
        sessionStorage.ReadAsync(ChatId, Arg.Any<string>()).Returns(BuildChatSession());
        var participantStorage = Substitute.For<IStorageContext<ChatParticipant>>();
        return new ChatSessionRepository(sessionStorage, new ChatParticipantRepository(participantStorage));
    }

    private static AgentMemoryPlugin BuildPlugin(IKernelMemory memory) =>
        new(
            Options.Create(BuildPromptsOptions()),
            BuildSessionRepository(),
            memory,
            BuildQdrant(),
            NullLogger<AgentMemoryPlugin>.Instance);

    /// <summary>
    /// A chat service that streams a plain answer and never asks for a function call, recording the
    /// text of every message in the history it is given (copied at call time).
    /// </summary>
    private static (IChatCompletionService Service, List<(AuthorRole Role, string Text)> Seen) BuildChatService()
    {
        var seen = new List<(AuthorRole, string)>();
        var service = Substitute.For<IChatCompletionService>();
        service
            .GetStreamingChatMessageContentsAsync(Arg.Any<ChatHistory>(), Arg.Any<PromptExecutionSettings?>(), Arg.Any<Kernel?>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                foreach (var m in ci.ArgAt<ChatHistory>(0))
                {
                    seen.Add((m.Role, m.Content ?? string.Empty));
                }

                return Stream(new[] { new StreamingChatMessageContent(AuthorRole.Assistant, Answer) });
            });
        return (service, seen);
    }

    private static async IAsyncEnumerable<StreamingChatMessageContent> Stream(
        StreamingChatMessageContent[] items,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
            await Task.Yield();
        }
    }

    private sealed record Turn(CopilotChatMessage Returned, CopilotChatMessage? Persisted, List<(AuthorRole Role, string Text)> Seen);

    private static async Task<Turn> RunTurnAsync(IKernelMemory memory, string message = "Summarize this video in one sentence.")
    {
        var (chatService, seen) = BuildChatService();
        var builder = Kernel.CreateBuilder();
        builder.Services.AddSingleton<IChatCompletionService>(chatService);
        var kernel = builder.Build();

        var messageStorage = Substitute.For<ICopilotChatMessageStorageContext>();
        messageStorage
            .QueryEntitiesAsync(Arg.Any<Func<CopilotChatMessage, bool>>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns(Array.Empty<CopilotChatMessage>());
        CopilotChatMessage? persisted = null;
        messageStorage
            .UpsertAsync(Arg.Do<CopilotChatMessage>(m => persisted = m))
            .Returns(Task.CompletedTask);

        var hub = Substitute.For<IHubContext<MessageRelayHub>>();
        var clients = Substitute.For<IHubClients>();
        hub.Clients.Returns(clients);
        clients.Group(Arg.Any<string>()).Returns(Substitute.For<IClientProxy>());

        var kernelConfigs = Substitute.For<IUserKernelConfigRepository>();
        kernelConfigs.GetConfigAsync(Arg.Any<string>(), Arg.Any<string?>()).Returns((UserKernelConfig?)null);

        var options = Options.Create(BuildPromptsOptions());
        using var meter = new System.Diagnostics.Metrics.Meter(AgentTelemetry.MeterName);
        var agent = new ChatCopilotAgent(
            kernel,
            new ChatMessageRepository(messageStorage),
            BuildSessionRepository(),
            hub,
            options,
            BuildPlugin(memory),
            new KbStatsPlugin(Substitute.For<IKbStatsBackend>(), NullLogger<KbStatsPlugin>.Instance),
            kernelConfigs,
            NullLogger<ChatCopilotAgent>.Instance,
            new AgentTelemetry(meter));

        var returned = await agent.ChatAsync(message, UserId, "Alice", ChatId, ContextId);
        return new Turn(returned, persisted, seen);
    }

    /// <summary>The agent instructions as they were before issue #2 (e4beaf7), for a turn that retrieved nothing.</summary>
    private static string InstructionsBeforeIssue2() => $"""
        {SystemDescription}

        You are a helpful AI assistant. When answering questions:

        1. If the user's question might benefit from context from previous conversations, documents,
           or video transcripts, use the Memory.SearchMemories tool to find relevant information.
           Pass the following parameters:
           - query: A search query describing what information you need
           - chatId: {ChatId}
           - userId: {UserId}
           - contextId: {ContextId}

        2. If you find relevant memories or documents, incorporate that information into your response
           and cite sources when appropriate.

        3. If no relevant memories are found, answer based on your general knowledge.

        4. Use the Memory.GetCurrentDateTime tool if you need the current date and time.

        5. For knowledge-base catalog questions, use the KbStats tools — these answer from metadata
           directly (no vector search needed) and are more accurate for catalog queries:

           KbStats.GetVideoCount — call this for questions like "how many videos do you have?",
           "how many transcripts?", "what is your content count?".
           Parameters:
           - userId: {UserId}
           - contextId: {ContextId}

           KbStats.FindVideoByTitle — call this for questions like "do you have a video called X?",
           "is there a video about X?", "find me a video on X".
           Parameters:
           - userId: {UserId}
           - contextId: {ContextId}
           - titleQuery: the title keyword or phrase the user mentioned

           KbStats.GetRecentVideos — call this for questions like "what is the most recent video?",
           "what was added this month?", "what is the newest video?".
           Parameters:
           - userId: {UserId}
           - contextId: {ContextId}
           - recencyType: "published" (by publication date) or "added" (by library add date)
           - limit: number of results (default 3)

        Current date: {DateTime.Now:yyyy-MM-dd}
        Knowledge cutoff: {KnowledgeCutoff}
        """;

    private const string RetrievedMarker = "Relevant context already retrieved for this question (cite it when you use it):";

    [Fact]
    public async Task CitationsPersistWhenTheModelNeverCallsTheTool()
    {
        var turn = await RunTurnAsync(BuildMemory(TranscriptResult()));

        Assert.Equal(Answer, turn.Returned.Content);
        Assert.NotNull(turn.Persisted);
        Assert.Same(turn.Returned, turn.Persisted);
        var citation = Assert.Single(turn.Persisted!.Citations!);
        Assert.Equal("https://www.youtube.com/watch?v=jNQXAC9IVRw", citation.Link);
        Assert.Equal("Me at the zoo", citation.SourceName);
        Assert.Equal("text/plain", citation.SourceContentType);
        Assert.Equal(TranscriptText, citation.Snippet);
        Assert.Equal(0.8, citation.RelevanceScore, 3);
        // Issue #13 P2: the persisted citation carries the import's identity from the partition tags.
        Assert.Equal("https://www.youtube.com/watch?v=jNQXAC9IVRw", citation.ContentUrl);
        Assert.Equal(12.3, citation.StartSeconds);
        Assert.Equal(18.0, citation.EndSeconds);
        Assert.Equal("Me at the zoo", citation.ContentTitle);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyOrThrowingSearchStillAnswersWithNoCitations(bool throws)
    {
        var turn = await RunTurnAsync(BuildMemory(throws: throws));

        Assert.Equal(Answer, turn.Returned.Content);
        Assert.NotNull(turn.Persisted);
        Assert.True(turn.Persisted!.Citations == null || !turn.Persisted.Citations.Any());
    }

    [Fact]
    public async Task RetrievedContextReachesTheModel()
    {
        var turn = await RunTurnAsync(BuildMemory(TranscriptResult()));

        var instructions = turn.Seen[0].Text;
        Assert.Contains(RetrievedMarker, instructions, StringComparison.Ordinal);
        Assert.Contains($"[TranscriptContent] {TranscriptText}", instructions, StringComparison.Ordinal);
        Assert.Contains("again only if", instructions, StringComparison.Ordinal);
        // The ids the model is asked to pass are still the trusted ones, and the user message is unchanged.
        Assert.Contains($"- contextId: {ContextId}", instructions, StringComparison.Ordinal);
        Assert.Equal((AuthorRole.User, "Summarize this video in one sentence."), turn.Seen[^1]);
    }

    [Fact]
    public async Task NothingRetrievedLeavesTheInstructionsUnchanged()
    {
        var turn = await RunTurnAsync(BuildMemory());

        Assert.Equal(InstructionsBeforeIssue2(), turn.Seen[0].Text);
    }

    [Fact]
    public async Task CitationMapAccumulatesAcrossSearches()
    {
        var memory = Substitute.For<IKernelMemory>();
        var results = new Queue<SearchResult>(new[]
        {
            TranscriptResult("https://www.youtube.com/watch?v=aaaaaaaaaaa"),
            TranscriptResult("https://www.youtube.com/watch?v=bbbbbbbbbbb"),
            TranscriptResult("https://www.youtube.com/watch?v=bbbbbbbbbbb"),
        });
        memory
            .SearchAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<MemoryFilter?>(), Arg.Any<ICollection<MemoryFilter>?>(),
                Arg.Any<double>(), Arg.Any<int>(), Arg.Any<IContext?>(), Arg.Any<CancellationToken>())
            .Returns(new SearchResult { Results = new List<Citation>() });
        memory
            .SearchAsync(Arg.Any<string>(), Arg.Is<string?>(c => c != null && c.EndsWith("-default")), Arg.Any<MemoryFilter?>(),
                Arg.Any<ICollection<MemoryFilter>?>(), Arg.Any<double>(), Arg.Any<int>(), Arg.Any<IContext?>(), Arg.Any<CancellationToken>())
            .Returns(_ => results.Dequeue());
        var plugin = BuildPlugin(memory);

        await plugin.SearchMemoriesAsync("first", ChatId, UserId, ContextId);
        Assert.Single(plugin.LastCitationMap);

        await plugin.SearchMemoriesAsync("second", ChatId, UserId, ContextId);
        Assert.Equal(2, plugin.LastCitationMap.Count);

        await plugin.SearchMemoriesAsync("same link again", ChatId, UserId, ContextId);
        Assert.Equal(2, plugin.LastCitationMap.Count);
    }

    [Fact]
    public async Task SameLinkTwiceIsOneCitation()
    {
        var memory = BuildMemory(TranscriptResult());
        var plugin = BuildPlugin(memory);

        await plugin.SearchMemoriesAsync("first", ChatId, UserId, ContextId);
        await plugin.SearchMemoriesAsync("again", ChatId, UserId, ContextId);

        Assert.Single(plugin.LastCitationMap);
    }
}
