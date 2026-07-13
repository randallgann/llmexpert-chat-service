// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Plan 03: AGT-01 and AGT-02 tests (GREEN)
//
// AGT-01: ChatCopilotAgent constructs with per-user kernel and correct dependencies.
// AGT-02: BuildAgentThreadAsync returns ChatHistoryAgentThread rehydrated from DB messages
//         in chronological order, excludes Document-type messages, excludes the current
//         (latest) user message, and maps AuthorRoles correctly.

#pragma warning disable SYSLIB0050 // FormatterServices obsolete in .NET 9+
#pragma warning disable SKEXP0110  // ChatHistoryAgentThread is for evaluation purposes only

using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CopilotChat.WebApi.Agents;
using CopilotChat.WebApi.Hubs;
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
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Agents;
using Microsoft.SemanticKernel.ChatCompletion;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// AGT-01 + AGT-02: ChatCopilotAgent construction and chat history rehydration.
/// All tests are [Trait("Category","Phase5")].
/// </summary>
public class ChatCopilotAgentTests
{
    // ---------------------------------------------------------------------------
    // Shared helpers
    // ---------------------------------------------------------------------------

    private static Kernel BuildKernel(IChatCompletionService chatService)
    {
        var builder = Kernel.CreateBuilder();
        builder.Services.AddSingleton<IChatCompletionService>(chatService);
        return builder.Build();
    }

    private static async IAsyncEnumerable<StreamingChatMessageContent> AsAsyncEnumerable(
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

    // ---------------------------------------------------------------------------
    // Helpers for building a minimal ChatCopilotAgent without infrastructure deps
    // ---------------------------------------------------------------------------

    private static (ChatCopilotAgent Agent, ICopilotChatMessageStorageContext MessageStorage) BuildMinimalAgentWithStorage(
        Kernel kernel,
        IEnumerable<CopilotChatMessage>? messages = null)
    {
        // Message repository
        var mockMessageStorage = Substitute.For<ICopilotChatMessageStorageContext>();
        var returnMessages = messages?.ToArray() ?? Array.Empty<CopilotChatMessage>();
        mockMessageStorage
            .QueryEntitiesAsync(
                Arg.Any<Func<CopilotChatMessage, bool>>(),
                Arg.Any<int>(),
                Arg.Any<int>())
            .Returns(returnMessages);
        var chatMessageRepo = new ChatMessageRepository(mockMessageStorage);

        // Session repository
        var mockParticipantStorage = Substitute.For<IStorageContext<ChatParticipant>>();
        var chatParticipantRepo = new ChatParticipantRepository(mockParticipantStorage);
        var mockSessionStorage = Substitute.For<IStorageContext<ChatSession>>();
        var chatSessionRepo = new ChatSessionRepository(mockSessionStorage, chatParticipantRepo);

        // Hub context (IHubContext mock chain from SignalRStreamingTests.cs)
        var mockClients = Substitute.For<IHubClients>();
        var mockClientProxy = Substitute.For<IClientProxy>();
        var mockHubContext = Substitute.For<IHubContext<MessageRelayHub>>();
        mockHubContext.Clients.Returns(mockClients);
        mockClients.Group(Arg.Any<string>()).Returns(mockClientProxy);

        // PromptsOptions — minimal valid values
        var promptsOptions = Options.Create(new PromptsOptions
        {
            CompletionTokenLimit = 4096,
            ResponseTokenLimit = 1024,
            FunctionCallingTokenLimit = 512,
        });

        // AgentMemoryPlugin backed by mock infrastructure
        var mockKernelMemory = Substitute.For<Microsoft.KernelMemory.IKernelMemory>();
        var mockQdrant = (QdrantCollectionManager)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(QdrantCollectionManager));
        var memoryPlugin = new AgentMemoryPlugin(
            promptsOptions,
            chatSessionRepo,
            mockKernelMemory,
            mockQdrant,
            NullLogger<AgentMemoryPlugin>.Instance);

        // UserKernelConfigRepository
        var mockUserKernelConfigRepo = Substitute.For<IUserKernelConfigRepository>();

        // KbStatsPlugin (Phase 20) — required ctor param, missing here was a pre-existing gap.
        var kbStatsPlugin = new KbStatsPlugin(Substitute.For<IKbStatsBackend>(), NullLogger<KbStatsPlugin>.Instance);

        // AgentTelemetry (Phase 6, OBS-03) — test-only ctor overload taking a raw Meter.
        var agentTelemetry = new AgentTelemetry(new System.Diagnostics.Metrics.Meter(AgentTelemetry.MeterName));

        var agent = new ChatCopilotAgent(
            kernel,
            chatMessageRepo,
            chatSessionRepo,
            mockHubContext,
            promptsOptions,
            memoryPlugin,
            kbStatsPlugin,
            mockUserKernelConfigRepo,
            NullLogger<ChatCopilotAgent>.Instance,
            agentTelemetry);

        return (agent, mockMessageStorage);
    }

    private static ChatCopilotAgent BuildMinimalAgent(Kernel kernel, IEnumerable<CopilotChatMessage>? messages = null)
        => BuildMinimalAgentWithStorage(kernel, messages).Agent;

    // ---------------------------------------------------------------------------
    // AGT-01 Test 1: Constructor does not throw with a valid kernel and dependencies
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void Constructs_WithKernelAndDependencies_DoesNotThrow()
    {
        // AGT-01: ChatCopilotAgent constructs successfully with per-user kernel.
        // The kernel is provided by the KernelManager (factory resolves it per-request).
        var mockChatService = Substitute.For<IChatCompletionService>();
        var kernel = BuildKernel(mockChatService);

        // Act — must not throw
        var exception = Record.Exception(() => BuildMinimalAgent(kernel));

        Assert.Null(exception);
    }

    // ---------------------------------------------------------------------------
    // AGT-02 Test 1: BuildAgentThreadAsync returns ChatHistoryAgentThread with ThreadId == chatId
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task BuildAgentThread_ReturnsChatHistoryAgentThread_WithThreadIdEqualsChatId()
    {
        // AGT-02: BuildAgentThreadAsync must return ChatHistoryAgentThread(history, threadId: chatId).
        var mockChatService = Substitute.For<IChatCompletionService>();
        var kernel = BuildKernel(mockChatService);

        // Arrange: empty message set so only constructor works
        var agent = BuildMinimalAgent(kernel, Array.Empty<CopilotChatMessage>());

        // Act: invoke via reflection — BuildAgentThreadAsync is private
        var chatId = "test-chat-id-001";
        var method = typeof(ChatCopilotAgent).GetMethod(
            "BuildAgentThreadAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method); // method must exist (renamed from BuildChatHistoryAsync)

        var result = await (Task<ChatHistoryAgentThread>)method!.Invoke(agent, new object[] { chatId, CancellationToken.None })!;

        Assert.NotNull(result);
        Assert.Equal(chatId, result.Id); // threadId: chatId is exposed as AgentThread.Id
    }

    // ---------------------------------------------------------------------------
    // AGT-02 Test 2: BuildAgentThreadAsync excludes the current (most-recent) user message
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task BuildAgentThread_ExcludesCurrentUserMessage()
    {
        // Arrange: two messages — an older one and a current (most-recent) user message.
        // The most-recent message (SkipLast(1) from reversed list) must be excluded.
        var chatId = "chat-skip-last-test";
        var olderMessage = new CopilotChatMessage(
            "user1", "Alice", chatId, "Older message", string.Empty, null,
            CopilotChatMessage.AuthorRoles.User, CopilotChatMessage.ChatMessageType.Message);
        var currentMessage = new CopilotChatMessage(
            "user1", "Alice", chatId, "Current user message", string.Empty, null,
            CopilotChatMessage.AuthorRoles.User, CopilotChatMessage.ChatMessageType.Message);

        // FindByChatIdAsync returns newest-first (the repository returns descending by timestamp).
        // PoC reverses and SkipLast(1), so current (last in DB order = first in reversed order
        // after SkipLast) is excluded.
        // In the mock, QueryEntitiesAsync returns messages in the order provided.
        // ChatMessageRepository.FindByChatIdAsync returns results in order newest-first
        // by slicing [skip..skip+count] from the ordered set.
        // Simplest: return [currentMessage, olderMessage] (newest first) — reverse gives
        // [olderMessage, currentMessage]; SkipLast(1) gives [olderMessage] only.
        var messages = new[] { currentMessage, olderMessage };

        var mockChatService = Substitute.For<IChatCompletionService>();
        var kernel = BuildKernel(mockChatService);
        var agent = BuildMinimalAgent(kernel, messages);

        var method = typeof(ChatCopilotAgent).GetMethod(
            "BuildAgentThreadAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var thread = await (Task<ChatHistoryAgentThread>)method!.Invoke(agent, new object[] { chatId, CancellationToken.None })!;

        // The thread's ChatHistory should contain only olderMessage, not currentMessage.
        var history = thread.ChatHistory;
        Assert.NotNull(history);
        Assert.Single(history);
        Assert.Equal("Older message", history[0].Content);
    }

    // ---------------------------------------------------------------------------
    // AGT-02 Test 3: BuildAgentThreadAsync maps Bot -> AssistantRole and User -> UserRole
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task BuildAgentThread_MapsBotRoleToAssistant_AndUserRoleToUser()
    {
        // AGT-02: Assert CopilotChatMessage.AuthorRoles.Bot maps to AuthorRole.Assistant
        // and AuthorRoles.User maps to AuthorRole.User inside ChatHistoryAgentThread.
        var chatId = "chat-role-mapping-test";

        // Simulate DB messages: newest first = [currentMsg, botMsg, userMsg]
        // After reverse+SkipLast(1): [userMsg, botMsg] (chronological, excluding current)
        var currentMsg = new CopilotChatMessage(
            "user1", "Alice", chatId, "Current user message (excluded)", string.Empty, null,
            CopilotChatMessage.AuthorRoles.User, CopilotChatMessage.ChatMessageType.Message);
        var botMsg = new CopilotChatMessage(
            "bot", "Bot", chatId, "Bot response", string.Empty, null,
            CopilotChatMessage.AuthorRoles.Bot, CopilotChatMessage.ChatMessageType.Message);
        var userMsg = new CopilotChatMessage(
            "user1", "Alice", chatId, "Hello", string.Empty, null,
            CopilotChatMessage.AuthorRoles.User, CopilotChatMessage.ChatMessageType.Message);

        var messages = new[] { currentMsg, botMsg, userMsg }; // newest-first

        var mockChatService = Substitute.For<IChatCompletionService>();
        var kernel = BuildKernel(mockChatService);
        var agent = BuildMinimalAgent(kernel, messages);

        var method = typeof(ChatCopilotAgent).GetMethod(
            "BuildAgentThreadAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var thread = await (Task<ChatHistoryAgentThread>)method!.Invoke(agent, new object[] { chatId, CancellationToken.None })!;

        var history = thread.ChatHistory;
        Assert.NotNull(history);
        Assert.Equal(2, history.Count);

        // After reverse+SkipLast(1): [userMsg, botMsg] in chronological order
        Assert.Equal(AuthorRole.User, history[0].Role);
        Assert.Equal("Hello", history[0].Content);

        Assert.Equal(AuthorRole.Assistant, history[1].Role);
        Assert.Equal("Bot response", history[1].Content);
    }
}
