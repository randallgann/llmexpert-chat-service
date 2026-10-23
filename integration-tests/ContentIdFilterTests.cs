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

#pragma warning disable IDE0130 // Same namespace as the other tests in this project.
namespace CopilotChat.IntegrationTests;
#pragma warning restore IDE0130

/// <summary>
/// TC3: the optional contentIds restriction of the transcript search. Absent, the search is today's
/// (one filter, no filter list); present, one filter per id, ORed by Kernel Memory, each keeping
/// today's condition and adding the content_id tag; malformed is ignored as absent; over the cap is
/// refused.
/// </summary>
public class ContentIdFilterTests
{
    private const string UserId = "user-alice";
    private const string ContextId = "ctx-default";
    private const string ChatId = "chat-1";
    private const string Query = "test query";
    private const int TokenLimit = 4000;
    private const string DefaultCollectionName = $"cc_{UserId}_{ContextId}-default";
    private static readonly string[] s_parsedIds = { "a1", "b2", "jNQXAC9IVRw" };
    private static readonly string[] s_twoIds = { "a1", "jNQXAC9IVRw" };
    private static readonly string[] s_restrictedIds = { "11111111-1111-4111-8111-111111111111", "jNQXAC9IVRw" };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[]")]
    [InlineData("[\"\", \"  \"]")]
    public void AbsentBlankOrEmptyIsUnrestricted(string? raw)
    {
        Assert.True(ContentIdFilter.TryParse(raw, out var ids));
        Assert.Null(ids);
    }

    [Fact]
    public void AJsonArrayOfStringsGivesTheIdsTrimmedWithoutDuplicates()
    {
        Assert.True(ContentIdFilter.TryParse("[\"a1\", \" b2 \", \"a1\", \"jNQXAC9IVRw\"]", out var ids));
        Assert.Equal(s_parsedIds, ids);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"ids\": [\"a\"]}")]
    [InlineData("[1, 2]")]
    [InlineData("\"a1\"")]
    [InlineData("null")]
    public void AnythingElseIsMalformed(string raw)
    {
        Assert.False(ContentIdFilter.TryParse(raw, out var ids));
        Assert.Null(ids);
    }

    [Fact]
    public void MoreThanTheCapIsRefusedAndTheCapItselfIsNot()
    {
        static string IdsJson(int count) =>
            System.Text.Json.JsonSerializer.Serialize(Enumerable.Range(0, count).Select(i => $"id-{i}"));

        Assert.Null(ContentIdFilter.Refusal(IdsJson(ContentIdFilter.MaxIds)));
        Assert.Equal(
            $"contentIds names {ContentIdFilter.MaxIds + 1} content ids; at most {ContentIdFilter.MaxIds} are allowed.",
            ContentIdFilter.Refusal(IdsJson(ContentIdFilter.MaxIds + 1)));
        Assert.Null(ContentIdFilter.Refusal(null));
        Assert.Null(ContentIdFilter.Refusal("not json"));
    }

    [Fact]
    public void EachFilterKeepsTodaysConditionAndAddsOneContentId()
    {
        var filters = ContentIdFilter.BuildFilters(s_twoIds);

        Assert.Equal(2, filters.Count);
        Assert.Equal(s_twoIds, filters.Select(f => Assert.Single(f[ContentIdFilter.ContentIdTag])));
        Assert.All(filters, f =>
        {
            Assert.True(f.ContainsKey(ContentIdFilter.ChatIdTag));
            Assert.Equal(2, f.Keys.Count);
        });
    }

    [Fact]
    public async Task WithoutContentIdsTheTranscriptSearchIsUnchanged()
    {
        var (sut, mockMemory) = BuildSut();

        await sut.QueryMemoriesAsync(Query, ChatId, TokenLimit, UserId, ContextId);

        // Today's call: one filter (the chat id tag), no filter list, threshold ~0.3, no limit.
        await mockMemory.Received(1).SearchAsync(
            Query,
            DefaultCollectionName,
            Arg.Is<MemoryFilter?>(f => f != null && f.ContainsKey(ContentIdFilter.ChatIdTag) && !f.ContainsKey(ContentIdFilter.ContentIdTag)),
            Arg.Is<ICollection<MemoryFilter>?>(f => f == null),
            Arg.Is<double>(d => Math.Abs(d - 0.3) < 0.01),
            -1,
            Arg.Any<IContext?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ContentIdsRestrictOnlyTheTranscriptSearchToOneOredFilterPerId()
    {
        var (sut, mockMemory) = BuildSut();
        var ids = s_restrictedIds;

        await sut.QueryMemoriesAsync(Query, ChatId, TokenLimit, UserId, ContextId, ids);

        await mockMemory.Received(1).SearchAsync(
            Query,
            DefaultCollectionName,
            Arg.Is<MemoryFilter?>(f => f == null),
            Arg.Is<ICollection<MemoryFilter>?>(f => f != null
                && f.Count == 2
                && f.All(x => x.ContainsKey(ContentIdFilter.ChatIdTag))
                && f.Select(x => x[ContentIdFilter.ContentIdTag].Single()).SequenceEqual(ids)),
            Arg.Is<double>(d => Math.Abs(d - 0.3) < 0.01),
            -1,
            Arg.Any<IContext?>(),
            Arg.Any<CancellationToken>());

        // The chat memories (the -memory collection) are searched without any content_id filter.
        await mockMemory.DidNotReceive().SearchAsync(
            Arg.Any<string>(),
            Arg.Is<string?>(c => c != null && !c.Contains("-default", StringComparison.Ordinal)),
            Arg.Any<MemoryFilter?>(),
            Arg.Is<ICollection<MemoryFilter>?>(f => f != null),
            Arg.Any<double>(),
            Arg.Any<int>(),
            Arg.Any<IContext?>(),
            Arg.Any<CancellationToken>());
    }

    private static (KernelMemoryRetriever sut, IKernelMemory mockMemory) BuildSut()
    {
        var chatSession = new ChatSession("Test Chat", "Test system description", ContextId) { Id = ChatId, MemoryBalance = 0.5f };
        var mockSessionStorage = Substitute.For<IStorageContext<ChatSession>>();
        mockSessionStorage.ReadAsync(ChatId, Arg.Any<string>()).Returns(chatSession);
        var mockParticipantStorage = Substitute.For<IStorageContext<ChatParticipant>>();
        mockParticipantStorage
            .QueryEntitiesAsync(Arg.Any<Func<ChatParticipant, bool>>())
            .Returns(Enumerable.Empty<ChatParticipant>());
        var chatSessionRepository = new ChatSessionRepository(mockSessionStorage, new ChatParticipantRepository(mockParticipantStorage));

        var mockMemory = Substitute.For<IKernelMemory>();
        mockMemory
            .SearchAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<MemoryFilter?>(),
                Arg.Any<ICollection<MemoryFilter>?>(),
                Arg.Any<double>(),
                Arg.Any<int>(),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(new SearchResult { Results = new List<Citation>() });

        var mockQdrant = Substitute.For<IQdrantCollectionManager>();
        mockQdrant.GetCollectionNameString(UserId, ContextId, "memory").Returns($"cc_{UserId}_{ContextId}-memory");
        mockQdrant.GetCollectionNameString(UserId, ContextId, "default").Returns(DefaultCollectionName);
        mockQdrant.EnsureCollectionExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(true);

        var options = new PromptsOptions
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

        var sut = new KernelMemoryRetriever(Options.Create(options), chatSessionRepository, mockMemory, mockQdrant, NullLogger.Instance);
        return (sut, mockMemory);
    }
}
