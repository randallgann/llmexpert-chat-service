// Copyright (c) Microsoft. All rights reserved.

// TC3 rework (TALKS_COLLECTION_PLAN.md §11.12, R-d). Production runs the agent path
// (UseAgentOrchestration = true), so the contentIds restriction lives in AgentMemoryPlugin's
// transcript search, set per request by the server and never by the model:
//   - an agent turn with contentIds restricts the automatic search before the model runs;
//   - a model-invoked Memory.SearchMemories is restricted whatever arguments it passes, and the
//     function has no parameter that could widen or drop the restriction;
//   - without contentIds the search is today's (an empty filter, no filter list);
//   - two concurrent requests do not share a restriction;
//   - the filter's tag and value are exactly what a real stored point carries (the lead's Qdrant
//     point from collection 4282d397, Fixtures/tc3-qdrant-point.json).

#pragma warning disable SKEXP0110 // ChatCompletionAgent is for evaluation purposes only

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CopilotChat.WebApi.Agents;
using CopilotChat.WebApi.Hubs;
using CopilotChat.WebApi.Models.Kernel;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.Chat;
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
using Xunit;

#pragma warning disable IDE0130 // Same namespace as the other tests in this project.
namespace CopilotChat.IntegrationTests;
#pragma warning restore IDE0130

public class AgentContentIdRestrictionTests
{
    private const string UserId = "user-alice";
    private const string ContextId = "ctx-1";
    private const string ChatId = "chat-1";
    private const string DefaultCollection = $"cc-{UserId}-{ContextId}-default";

    private static readonly string[] s_ids = { "4d9e8bc3-a1a2-4d32-a29c-ba698e08d4f9", "jNQXAC9IVRw" };
    private static readonly string[] s_searchParameters = { "query", "chatId", "userId", "contextId" };
    private static readonly string[] s_unknownId = { "00000000-0000-4000-8000-000000000000" };
    private static readonly string[] s_realTalkUrl = { "https://www.youtube.com/watch?v=82WO6R--wxo" };

    /// <summary>One SearchAsync call as the mock saw it.</summary>
    private sealed record SearchCall(string Query, string? Index, MemoryFilter? Filter, ICollection<MemoryFilter>? Filters);

    private static PromptsOptions BuildPromptsOptions() => new()
    {
        CompletionTokenLimit = 4096,
        ResponseTokenLimit = 1024,
        FunctionCallingTokenLimit = 512,
        MemoryIndexName = "copilot-chat",
        DocumentMemoryName = "DocumentMemory",
        LongTermMemoryName = "LongTermMemory",
        WorkingMemoryName = "WorkingMemory",
        KnowledgeCutoffDate = "Saturday, January 1, 2022",
    };

    /// <summary>A memory mock recording every SearchAsync call; each call yields once, so calls interleave.</summary>
    private static (IKernelMemory Memory, List<SearchCall> Calls) BuildMemory()
    {
        var calls = new List<SearchCall>();
        var memory = Substitute.For<IKernelMemory>();
        memory
            .SearchAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<MemoryFilter?>(), Arg.Any<ICollection<MemoryFilter>?>(),
                Arg.Any<double>(), Arg.Any<int>(), Arg.Any<IContext?>(), Arg.Any<CancellationToken>())
            .Returns(async ci =>
            {
                lock (calls)
                {
                    calls.Add(new SearchCall(ci.ArgAt<string>(0), ci.ArgAt<string?>(1), ci.ArgAt<MemoryFilter?>(2), ci.ArgAt<ICollection<MemoryFilter>?>(3)));
                }

                await Task.Delay(10);
                return new SearchResult { Results = new List<Citation>() };
            });
        return (memory, calls);
    }

    private static ChatSessionRepository BuildSessionRepository()
    {
        var sessionStorage = Substitute.For<IStorageContext<ChatSession>>();
        sessionStorage.ReadAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(ci => new ChatSession("Test Chat", "Test system description", ContextId) { Id = ci.ArgAt<string>(0), MemoryBalance = 0.5f });
        var participantStorage = Substitute.For<IStorageContext<ChatParticipant>>();
        return new ChatSessionRepository(sessionStorage, new ChatParticipantRepository(participantStorage));
    }

    private static AgentMemoryPlugin BuildPlugin(IKernelMemory memory)
    {
        var qdrant = Substitute.For<IQdrantCollectionManager>();
        qdrant.GetCollectionNameString(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(ci => $"cc-{ci.ArgAt<string>(0)}-{ci.ArgAt<string>(1)}-{ci.ArgAt<string>(2)}");
        qdrant.EnsureCollectionExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        return new AgentMemoryPlugin(Options.Create(BuildPromptsOptions()), BuildSessionRepository(), memory, qdrant, NullLogger<AgentMemoryPlugin>.Instance);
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

    /// <summary>One agent turn (the flag-on path), with a model that answers without calling a tool.</summary>
    private static Task RunAgentTurnAsync(IKernelMemory memory, IReadOnlyCollection<string>? contentIds) =>
        RunAgentTurnAsync(BuildPlugin(memory), contentIds);

    private static async Task RunAgentTurnAsync(AgentMemoryPlugin plugin, IReadOnlyCollection<string>? contentIds)
    {
        var chatService = Substitute.For<IChatCompletionService>();
        chatService
            .GetStreamingChatMessageContentsAsync(Arg.Any<ChatHistory>(), Arg.Any<PromptExecutionSettings?>(), Arg.Any<Kernel?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Stream(new[] { new StreamingChatMessageContent(AuthorRole.Assistant, "An answer.") }));
        var builder = Kernel.CreateBuilder();
        builder.Services.AddSingleton(chatService);
        var kernel = builder.Build();

        var messageStorage = Substitute.For<ICopilotChatMessageStorageContext>();
        messageStorage
            .QueryEntitiesAsync(Arg.Any<Func<CopilotChatMessage, bool>>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns(Array.Empty<CopilotChatMessage>());
        var hub = Substitute.For<IHubContext<MessageRelayHub>>();
        var clients = Substitute.For<IHubClients>();
        hub.Clients.Returns(clients);
        clients.Group(Arg.Any<string>()).Returns(Substitute.For<IClientProxy>());
        var kernelConfigs = Substitute.For<IUserKernelConfigRepository>();
        kernelConfigs.GetConfigAsync(Arg.Any<string>(), Arg.Any<string?>()).Returns((UserKernelConfig?)null);

        using var meter = new System.Diagnostics.Metrics.Meter(AgentTelemetry.MeterName);
        var agent = new ChatCopilotAgent(
            kernel,
            new ChatMessageRepository(messageStorage),
            BuildSessionRepository(),
            hub,
            Options.Create(BuildPromptsOptions()),
            plugin,
            new KbStatsPlugin(Substitute.For<IKbStatsBackend>(), NullLogger<KbStatsPlugin>.Instance),
            kernelConfigs,
            NullLogger<ChatCopilotAgent>.Instance,
            new AgentTelemetry(meter));

        await agent.ChatAsync("How should you evaluate AI coding agents?", UserId, "Alice", ChatId, ContextId, null, contentIds);
    }

    private static bool IsRestrictedTo(SearchCall call, IEnumerable<string> ids) =>
        call.Filter is null
        && call.Filters is not null
        && call.Filters.Select(f => Assert.Single(f[ContentIdFilter.ContentIdTag])).SequenceEqual(ids)
        && call.Filters.All(f => f.Keys.Count == 1);

    private static bool IsUnrestricted(SearchCall call) =>
        call.Filter is not null && call.Filter.Keys.Count == 0 && call.Filters is null;

    [Fact]
    public async Task AnAgentTurnWithContentIdsRestrictsTheAutomaticTranscriptSearchOnly()
    {
        var (memory, calls) = BuildMemory();

        await RunAgentTurnAsync(memory, s_ids);

        var transcript = Assert.Single(calls, c => c.Index == DefaultCollection);
        Assert.True(IsRestrictedTo(transcript, s_ids), "the transcript search must carry one content_id filter per id and no filter");
        // The chat-memory searches (the -memory collection) never carry a content_id restriction.
        Assert.All(calls.Where(c => c.Index != DefaultCollection), c =>
        {
            Assert.Null(c.Filters);
            Assert.False(c.Filter?.ContainsKey(ContentIdFilter.ContentIdTag) ?? false);
        });
    }

    [Fact]
    public async Task AnAgentTurnWithoutContentIdsSearchesAsToday()
    {
        var (memory, calls) = BuildMemory();

        await RunAgentTurnAsync(memory, null);

        Assert.True(IsUnrestricted(Assert.Single(calls, c => c.Index == DefaultCollection)), "unrestricted: today's empty filter, no filter list");
    }

    [Fact]
    public async Task AModelInvokedSearchIsRestrictedWhateverItsArguments()
    {
        var (memory, calls) = BuildMemory();
        var plugin = BuildPlugin(memory);
        plugin.RestrictTranscriptSearch(s_ids);
        var kernel = Kernel.CreateBuilder().Build();
        kernel.ImportPluginFromObject(plugin, "Memory");

        // The model's view of the tool: no parameter for content ids.
        var function = kernel.Plugins["Memory"]["SearchMemories"];
        Assert.Equal(s_searchParameters, function.Metadata.Parameters.Select(p => p.Name));

        // Arbitrary arguments, including an attempt to lift the restriction: still restricted.
        await kernel.InvokeAsync(function, new KernelArguments
        {
            ["query"] = "anything at all",
            ["chatId"] = "chat-other",
            ["userId"] = UserId,
            ["contextId"] = ContextId,
            ["contentIds"] = "[]",
        });

        Assert.True(IsRestrictedTo(Assert.Single(calls, c => c.Index == DefaultCollection), s_ids));
    }

    [Fact]
    public async Task ARestrictionIsLiftedOnlyByTheServer()
    {
        var (memory, calls) = BuildMemory();
        var plugin = BuildPlugin(memory);

        plugin.RestrictTranscriptSearch(s_ids);
        plugin.RestrictTranscriptSearch(Array.Empty<string>());
        await plugin.SearchMemoriesAsync("q", ChatId, UserId, ContextId);

        Assert.True(IsUnrestricted(Assert.Single(calls, c => c.Index == DefaultCollection)), "an empty list lifts the restriction");
        Assert.DoesNotContain(
            typeof(AgentMemoryPlugin).GetMethod(nameof(AgentMemoryPlugin.RestrictTranscriptSearch))!.GetCustomAttributes(),
            a => a is KernelFunctionAttribute);
    }

    [Fact]
    public async Task ConcurrentRequestsDoNotShareARestriction()
    {
        var (memory, calls) = BuildMemory();
        var restricted = BuildPlugin(memory);
        var open = BuildPlugin(memory);
        restricted.RestrictTranscriptSearch(s_ids);

        // Interleaved: each search yields inside the mock, so the two requests overlap.
        await Task.WhenAll(
            Enumerable.Range(0, 5).SelectMany(i => new[]
            {
                restricted.SearchMemoriesAsync($"restricted-{i}", ChatId, UserId, ContextId),
                open.SearchMemoriesAsync($"open-{i}", ChatId, UserId, ContextId),
            }));

        var transcript = calls.Where(c => c.Index == DefaultCollection).ToList();
        Assert.Equal(10, transcript.Count);
        Assert.All(transcript.Where(c => c.Query.StartsWith("restricted-", StringComparison.Ordinal)), c => Assert.True(IsRestrictedTo(c, s_ids)));
        Assert.All(transcript.Where(c => c.Query.StartsWith("open-", StringComparison.Ordinal)), c => Assert.True(IsUnrestricted(c)));

        // No static state could carry a restriction across requests: the plugin holds it per instance.
        Assert.Empty(typeof(AgentMemoryPlugin)
            .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => !f.IsLiteral));
    }

    [Fact]
    public void ThePluginIsRequestScopedAndTheControllerHandsTheAgentTheIds()
    {
        string webapi = Path.Combine(TestDirectory(), "..", "webapi");
        string services = File.ReadAllText(Path.Combine(webapi, "Extensions", "ServiceExtensions.cs"));
        Assert.Contains("services.AddScoped<AgentMemoryPlugin>();", services, StringComparison.Ordinal);

        string controller = File.ReadAllText(Path.Combine(webapi, "Controllers", "ChatController.cs"));
        int agentCall = controller.IndexOf("var botMessage = await agent.ChatAsync(", StringComparison.Ordinal);
        Assert.True(agentCall > 0);
        string call = controller[agentCall..controller.IndexOf(';', agentCall)];
        Assert.Contains("agentContentIds,", call, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAgentFilterMatchesTheTagsOfARealStoredPoint()
    {
        var tags = StoredPointTags();
        string contentId = tags.Single(t => t.StartsWith("content_id:", StringComparison.Ordinal))["content_id:".Length..];

        // The stored content_id is the video's uuid, the same id the document id carries.
        Assert.Contains($"__document_id:content_{contentId}_005", tags);

        // Every condition of the agent's filter for that id is a tag the point carries, as key:value.
        var filter = Assert.Single(ContentIdFilter.BuildAgentFilters(new[] { contentId }));
        Assert.All(filter.SelectMany(kv => kv.Value.Select(v => $"{kv.Key}:{v}")), condition => Assert.Contains(condition, tags));

        // The legacy path's content_id condition is the same tag.
        var legacy = Assert.Single(ContentIdFilter.BuildFilters(new[] { contentId }));
        Assert.Contains($"{ContentIdFilter.ContentIdTag}:{Assert.Single(legacy[ContentIdFilter.ContentIdTag])}", tags);

        // A different id matches nothing on this point.
        var other = Assert.Single(ContentIdFilter.BuildAgentFilters(s_unknownId));
        Assert.DoesNotContain($"content_id:{Assert.Single(other[ContentIdFilter.ContentIdTag])}", tags);
    }

    /// <summary>
    /// The agent path (what ChatController runs when UseAgentOrchestration is true, as in production)
    /// against the real stored point. The memory mock applies Kernel Memory's tag semantics to two
    /// points: the lead's real point from collection 4282d397, and the same point as another talk (a
    /// different content_id). A filter list is ORed, each filter's tags are ANDed as key:value, and an
    /// empty filter matches everything. Restricted to the real talk's id, the turn cites only that talk;
    /// unrestricted, it cites both.
    /// </summary>
    [Fact]
    public async Task TheAgentPathAgainstTheRealStoredPointCitesOnlyTheRestrictedTalk()
    {
        var realTags = StoredPointTags();
        string realId = realTags.Single(t => t.StartsWith("content_id:", StringComparison.Ordinal))["content_id:".Length..];
        const string OtherId = "0a7b29c2-2f2a-444e-9465-900681d802ab";
        var otherTags = realTags.Select(t => t.Replace(realId, OtherId, StringComparison.Ordinal).Replace("82WO6R--wxo", "03l29gJXpCE", StringComparison.Ordinal)).ToList();

        static bool Matches(MemoryFilter filter, List<string> tags) =>
            filter.All(kv => kv.Value.All(v => tags.Contains($"{kv.Key}:{v}")));

        static Citation ToCitation(List<string> tags)
        {
            var partition = new Citation.Partition { Text = "Spoken Words: how to evaluate coding agents.", Relevance = 0.8f };
            foreach (var group in tags.Select(t => t.Split(':', 2)).GroupBy(kv => kv[0]))
            {
                partition.Tags[group.Key] = group.Select(kv => (string?)kv[1]).ToList();
            }

            string url = tags.Single(t => t.StartsWith("content_url:", StringComparison.Ordinal))["content_url:".Length..];
            var citation = new Citation { DocumentId = tags[0]["__document_id:".Length..], SourceName = "talk", SourceContentType = "text/plain", Link = url };
            citation.Partitions.Add(partition);
            return citation;
        }

        var memory = Substitute.For<IKernelMemory>();
        memory
            .SearchAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<MemoryFilter?>(), Arg.Any<ICollection<MemoryFilter>?>(),
                Arg.Any<double>(), Arg.Any<int>(), Arg.Any<IContext?>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                if (ci.ArgAt<string?>(1) != DefaultCollection)
                {
                    return new SearchResult { Results = new List<Citation>() };
                }

                var all = new List<MemoryFilter>(ci.ArgAt<ICollection<MemoryFilter>?>(3) ?? Array.Empty<MemoryFilter>());
                if (ci.ArgAt<MemoryFilter?>(2) is { } single)
                {
                    all.Add(single); // Kernel Memory ORs a lone filter into the list
                }

                var points = new[] { realTags, otherTags }.Where(tags => all.Count == 0 || all.Any(f => Matches(f, tags)));
                return new SearchResult { Results = points.Select(ToCitation).ToList() };
            });

        var restricted = BuildPlugin(memory);
        await RunAgentTurnAsync(restricted, new[] { realId });
        Assert.Equal(s_realTalkUrl, restricted.LastCitationMap.Keys);

        var unrestricted = BuildPlugin(memory);
        await RunAgentTurnAsync(unrestricted, null);
        Assert.Equal(2, unrestricted.LastCitationMap.Count);
    }

    private static List<string> StoredPointTags()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestDirectory(), "Fixtures", "tc3-qdrant-point.json")));
        return json.RootElement.GetProperty("result").GetProperty("points")[0].GetProperty("payload").GetProperty("tags")
            .EnumerateArray().Select(t => t.GetString()!).ToList();
    }

    private static string TestDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
