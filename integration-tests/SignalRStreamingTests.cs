// Copyright (c) Microsoft. All rights reserved.

// INT-06: SignalR streaming relay assertion
//
// Implementation note: ChatPlugin's constructor takes several concrete repository types
// (ChatMessageRepository, ChatSessionRepository, QdrantCollectionManager) that are not
// trivially constructable without infrastructure dependencies. The streaming relay seam
// under test — StreamResponseToClientAsync — is a private method that only needs
// (a) _kernel with a registered IChatCompletionService substitute and
// (b) _messageRelayHubContext set to a mock IHubContext<MessageRelayHub>.
//
// Rather than constructing the full object graph (which would pull in Qdrant, storage
// contexts, PromptsOptions, DocumentMemoryOptions, etc.), we use targeted field-injection
// via reflection to wire only the two fields the private method reads. This is the
// "narrower seam via reflection" approach explicitly permitted by 03-03-PLAN.md Task 1.
//
// IHubContext<MessageRelayHub> chain mockability with NSubstitute 5.3.0:
//   Substitute.For<IHubContext<MessageRelayHub>>() → works (interface).
//   Substitute.For<IHubClients>() → works (interface).
//   Substitute.For<IClientProxy>() → works (interface).
//   mockHubContext.Clients.Returns(mockClients) → works via NSubstitute property stub.
//   mockClients.Group(Arg.Any<string>()).Returns(mockClientProxy) → works.
// The chain IS fully mockable; the reflection seam is the only non-standard element.
// See RESEARCH.md Open Question 3 for the fallback rationale (not needed here).

#pragma warning disable SYSLIB0050 // FormatterServices obsolete in .NET 9+; needed here for uninitialized object creation

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CopilotChat.WebApi.Hubs;
using CopilotChat.WebApi.Models.Response;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.Chat;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Storage;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// INT-06: Verifies that ChatPlugin's streaming path relays chunks (including tool-call
/// chunks) to IHubContext&lt;MessageRelayHub&gt;.Clients.Group(chatId).SendAsync in the
/// correct quantity and using the correct group ID.
/// </summary>
public class SignalRStreamingTests
{
    // ---------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Build a ChatPlugin instance using only the dependencies required by
    /// StreamResponseToClientAsync, injecting the rest as minimal mocks/stubs.
    /// QdrantCollectionManager is created via GetUninitializedObject because it is a
    /// non-sealed concrete class whose constructor requires IConfiguration +
    /// IHttpClientFactory which are not trivially available in test context, and
    /// StreamResponseToClientAsync does not invoke it.
    /// </summary>
    private static ChatPlugin BuildMinimalChatPlugin(
        Kernel kernel,
        IHubContext<MessageRelayHub> hubContext)
    {
        var mockMessageStorage = Substitute.For<ICopilotChatMessageStorageContext>();
        // QueryEntitiesAsync returns empty list — CreateBotMessageOnClient calls into FindByChatIdAsync
        // which delegates to QueryEntitiesAsync. An empty result is fine; we only care about hub relay calls.
        mockMessageStorage
            .QueryEntitiesAsync(
                Arg.Any<Func<CopilotChat.WebApi.Models.Storage.CopilotChatMessage, bool>>(),
                Arg.Any<int>(),
                Arg.Any<int>())
            .Returns(Array.Empty<CopilotChat.WebApi.Models.Storage.CopilotChatMessage>());

        var chatMessageRepo = new ChatMessageRepository(mockMessageStorage);

        var mockParticipantStorage = Substitute.For<IStorageContext<CopilotChat.WebApi.Models.Storage.ChatParticipant>>();
        var chatParticipantRepo = new ChatParticipantRepository(mockParticipantStorage);

        var mockSessionStorage = Substitute.For<IStorageContext<CopilotChat.WebApi.Models.Storage.ChatSession>>();
        var chatSessionRepo = new ChatSessionRepository(mockSessionStorage, chatParticipantRepo);

        // PromptsOptions: use minimal valid values.
        var promptsOptions = Options.Create(new PromptsOptions
        {
            CompletionTokenLimit = 4096,
            ResponseTokenLimit = 1024,
            FunctionCallingTokenLimit = 512,
        });

        // DocumentMemoryOptions: defaults are fine.
        var docImportOptions = Options.Create(new DocumentMemoryOptions());

        // QdrantCollectionManager: concrete class, ctor needs IConfiguration + IHttpClientFactory.
        // StreamResponseToClientAsync does not call it, so an uninitialized instance is safe here.
        var mockQdrantConcrete = (QdrantCollectionManager)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(QdrantCollectionManager));

        var mockUserKernelConfigRepo = Substitute.For<IUserKernelConfigRepository>();
        var mockKernelMemory = Substitute.For<Microsoft.KernelMemory.IKernelMemory>();

        return new ChatPlugin(
            kernel,
            mockKernelMemory,
            chatMessageRepo,
            chatSessionRepo,
            hubContext,
            promptsOptions,
            docImportOptions,
            NullLogger.Instance,
            NullLoggerFactory.Instance,
            mockQdrantConcrete,
            mockUserKernelConfigRepo);
    }

    /// <summary>
    /// Build a BotResponsePrompt with a simple one-message ChatHistory (the only field
    /// StreamResponseToClientAsync passes to the chat completion service).
    /// </summary>
    private static BotResponsePrompt BuildPrompt()
    {
        var history = new ChatHistory();
        history.AddUserMessage("Hello");
        return new BotResponsePrompt("persona", "audience", "intent", "memories", "history", history);
    }

    /// <summary>
    /// Invoke the private StreamResponseToClientAsync method via reflection.
    /// Explicitly permitted as "narrower seam" approach by 03-03-PLAN.md Task 1 action block.
    /// </summary>
    private static async Task InvokeStreamResponseToClientAsync(
        ChatPlugin plugin,
        string chatId,
        string userId,
        BotResponsePrompt prompt,
        CancellationToken cancellationToken = default)
    {
        var method = typeof(ChatPlugin).GetMethod(
            "StreamResponseToClientAsync",
            BindingFlags.NonPublic | BindingFlags.Instance);

        if (method == null)
        {
            throw new InvalidOperationException(
                "ChatPlugin.StreamResponseToClientAsync not found via reflection. " +
                "The method may have been renamed or removed.");
        }

        var task = (Task?)method.Invoke(plugin, [chatId, userId, prompt, cancellationToken, null]);
        if (task == null)
        {
            throw new InvalidOperationException("Reflection invoke returned null Task.");
        }

        await task;
    }

    /// <summary>
    /// Create a Kernel with the given IChatCompletionService substitute registered.
    /// </summary>
    private static Kernel BuildKernel(IChatCompletionService chatService)
    {
        var builder = Kernel.CreateBuilder();
        builder.Services.AddSingleton<IChatCompletionService>(chatService);
        return builder.Build();
    }

    /// <summary>
    /// Create a simple IAsyncEnumerable from an array without relying on System.Linq.Async
    /// (which may be transitively included twice, causing an ambiguous call).
    /// </summary>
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
    // Test 1: Content chunks are relayed to the SignalR group
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task StreamResponseToClientAsync_RelaysContentChunks_ToSignalRGroup()
    {
        // Arrange — streaming source: two content chunks
        var fakeChunks = new[]
        {
            new StreamingChatMessageContent(AuthorRole.Assistant, "Hello"),
            new StreamingChatMessageContent(AuthorRole.Assistant, " world"),
        };

        var mockChatService = Substitute.For<IChatCompletionService>();
        mockChatService
            .GetStreamingChatMessageContentsAsync(
                Arg.Any<ChatHistory>(),
                Arg.Any<PromptExecutionSettings?>(),
                Arg.Any<Kernel?>(),
                Arg.Any<CancellationToken>())
            .Returns(AsAsyncEnumerable(fakeChunks));

        var kernel = BuildKernel(mockChatService);

        var mockClients = Substitute.For<IHubClients>();
        var mockClientProxy = Substitute.For<IClientProxy>();
        var mockHubContext = Substitute.For<IHubContext<MessageRelayHub>>();
        mockHubContext.Clients.Returns(mockClients);
        mockClients.Group(Arg.Any<string>()).Returns(mockClientProxy);

        var plugin = BuildMinimalChatPlugin(kernel, mockHubContext);
        var prompt = BuildPrompt();

        // Act
        await InvokeStreamResponseToClientAsync(plugin, "chat-1", "user-alice", prompt);

        // Assert — UpdateMessageOnClient fires once per chunk (2 chunks = 2 ReceiveMessageUpdate calls).
        // SendAsync is an extension method; the actual interface method is SendCoreAsync.
        await mockClientProxy.Received(2).SendCoreAsync(
            Arg.Is<string>(s => s == "ReceiveMessageUpdate"),
            Arg.Any<object[]>(),
            Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------------------
    // Test 2: Tool-call chunk mid-stream does not break relay (3 calls total)
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task StreamResponseToClientAsync_RelaysToolCallChunk_WithoutCorruption()
    {
        // Arrange — streaming source: content, tool-call, content (3 chunks)
        // A tool-call chunk: AuthorRole.Assistant with null text content, representing
        // a mid-stream function call invocation (the "tool calls mid-stream without
        // corrupting response" criterion from ROADMAP success criterion 4).
        var toolCallChunk = new StreamingChatMessageContent(AuthorRole.Assistant, null);

        var fakeChunks = new[]
        {
            new StreamingChatMessageContent(AuthorRole.Assistant, "Hello"),
            toolCallChunk,
            new StreamingChatMessageContent(AuthorRole.Assistant, " world"),
        };

        var mockChatService = Substitute.For<IChatCompletionService>();
        mockChatService
            .GetStreamingChatMessageContentsAsync(
                Arg.Any<ChatHistory>(),
                Arg.Any<PromptExecutionSettings?>(),
                Arg.Any<Kernel?>(),
                Arg.Any<CancellationToken>())
            .Returns(AsAsyncEnumerable(fakeChunks));

        var kernel = BuildKernel(mockChatService);

        var mockClients = Substitute.For<IHubClients>();
        var mockClientProxy = Substitute.For<IClientProxy>();
        var mockHubContext = Substitute.For<IHubContext<MessageRelayHub>>();
        mockHubContext.Clients.Returns(mockClients);
        mockClients.Group(Arg.Any<string>()).Returns(mockClientProxy);

        var plugin = BuildMinimalChatPlugin(kernel, mockHubContext);
        var prompt = BuildPrompt();

        // Act
        await InvokeStreamResponseToClientAsync(plugin, "chat-1", "user-alice", prompt);

        // Assert — all 3 chunks trigger UpdateMessageOnClient relay calls.
        // SendAsync is an extension method; the actual interface method is SendCoreAsync.
        await mockClientProxy.Received(3).SendCoreAsync(
            Arg.Is<string>(s => s == "ReceiveMessageUpdate"),
            Arg.Any<object[]>(),
            Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------------------
    // Test 3: Group routing uses chatId (not userId or a wildcard)
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task StreamResponseToClientAsync_RoutesRelayToCorrectGroup_ByChatId()
    {
        // Arrange
        const string chatId = "chat-scoped-group-42";
        const string userId = "user-alice";

        var fakeChunks = new[]
        {
            new StreamingChatMessageContent(AuthorRole.Assistant, "Hi"),
        };

        var mockChatService = Substitute.For<IChatCompletionService>();
        mockChatService
            .GetStreamingChatMessageContentsAsync(
                Arg.Any<ChatHistory>(),
                Arg.Any<PromptExecutionSettings?>(),
                Arg.Any<Kernel?>(),
                Arg.Any<CancellationToken>())
            .Returns(AsAsyncEnumerable(fakeChunks));

        var kernel = BuildKernel(mockChatService);

        var mockClients = Substitute.For<IHubClients>();
        var mockClientProxy = Substitute.For<IClientProxy>();
        var mockHubContext = Substitute.For<IHubContext<MessageRelayHub>>();
        mockHubContext.Clients.Returns(mockClients);
        mockClients.Group(Arg.Any<string>()).Returns(mockClientProxy);

        var plugin = BuildMinimalChatPlugin(kernel, mockHubContext);
        var prompt = BuildPrompt();

        // Act
        await InvokeStreamResponseToClientAsync(plugin, chatId, userId, prompt);

        // Assert — Group() was called with the exact chatId for the ReceiveMessageUpdate relay.
        // CreateBotMessageOnClient also calls Group(chatId) — total calls include both
        // the ReceiveMessage (initial) and ReceiveMessageUpdate (per chunk) calls.
        mockClients.Received().Group(Arg.Is<string>(s => s == chatId));

        // Confirm userId was NOT used as the group key (chat-scoped delivery, not user-scoped)
        mockClients.DidNotReceive().Group(Arg.Is<string>(s => s == userId));
    }
}
