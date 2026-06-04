// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Wave 0 test scaffolds for AGT-01 and AGT-02
//
// AGT-01: ChatCopilotAgent constructs with per-user kernel and correct dependencies.
// AGT-02: BuildChatHistoryAsync (to be refactored to return ChatHistoryAgentThread)
//         rehydrates messages in chronological order, excludes Document-type messages,
//         excludes the current (latest) user message, and maps AuthorRoles correctly.
//
// These tests are RED by design — they fail via Assert.Fail markers where the target
// symbols (ChatHistoryAgentThread, factory-style DI) do not yet exist.
// Downstream Plan 03 flips them GREEN.

#pragma warning disable SYSLIB0050 // FormatterServices obsolete in .NET 9+

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CopilotChat.WebApi.Agents;
using CopilotChat.WebApi.Hubs;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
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
/// AGT-01 + AGT-02: ChatCopilotAgent construction and chat history rehydration.
/// All tests are [Trait("Category","Phase5")] and RED until Plan 03 implements the targets.
/// </summary>
public class ChatCopilotAgentTests
{
    // ---------------------------------------------------------------------------
    // Shared helpers (copied from SignalRStreamingTests.cs lines 169-174)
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

    private static ChatCopilotAgent BuildMinimalAgent(Kernel kernel)
    {
        // Message repository
        var mockMessageStorage = Substitute.For<ICopilotChatMessageStorageContext>();
        mockMessageStorage
            .QueryEntitiesAsync(
                Arg.Any<Func<CopilotChatMessage, bool>>(),
                Arg.Any<int>(),
                Arg.Any<int>())
            .Returns(Array.Empty<CopilotChatMessage>());
        var chatMessageRepo = new ChatMessageRepository(mockMessageStorage);

        // Session repository
        var mockParticipantStorage = Substitute.For<IStorageContext<ChatParticipant>>();
        var chatParticipantRepo = new ChatParticipantRepository(mockParticipantStorage);
        var mockSessionStorage = Substitute.For<IStorageContext<ChatSession>>();
        var chatSessionRepo = new ChatSessionRepository(mockSessionStorage, chatParticipantRepo);

        // Hub context (IHubContext mock chain from SignalRStreamingTests.cs lines 217-221)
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

        return new ChatCopilotAgent(
            kernel,
            chatMessageRepo,
            chatSessionRepo,
            mockHubContext,
            promptsOptions,
            memoryPlugin,
            mockUserKernelConfigRepo,
            NullLogger<ChatCopilotAgent>.Instance);
    }

    // ---------------------------------------------------------------------------
    // AGT-01 Test 1: Constructor does not throw with a valid kernel and dependencies
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void Constructs_WithKernelAndDependencies_DoesNotThrow()
    {
        // This test is RED because the PoC constructor does NOT accept the factory-style
        // DI inputs (IChatCopilotAgentFactory / ActivatorUtilities injection).
        // Plan 03 will refactor to factory DI.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 03: constructor must accept factory-style DI inputs (IChatCopilotAgentFactory.Create(kernel) path). PoC constructor directly takes Kernel which Plan 03 will route through factory.");
    }

    // ---------------------------------------------------------------------------
    // AGT-02 Test 1: BuildAgentThread returns thread with ThreadId == chatId
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void BuildAgentThread_ReturnsChatHistoryAgentThread_WithThreadIdEqualsChatId()
    {
        // RED — ChatHistoryAgentThread does not yet exist in this codebase.
        // Plan 03 changes BuildChatHistoryAsync to return ChatHistoryAgentThread(history, threadId: chatId).
        Assert.Fail("Wave 0 scaffold — implemented by Plan 03: BuildChatHistoryAsync must return ChatHistoryAgentThread(history, threadId: chatId). Type does not exist until Plan 03 adopts SK Agents 1.72.0 ChatHistoryAgentThread.");
    }

    // ---------------------------------------------------------------------------
    // AGT-02 Test 2: BuildAgentThread excludes the current (most-recent) user message
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void BuildAgentThread_ExcludesCurrentUserMessage()
    {
        // RED — asserts the thread shape which requires ChatHistoryAgentThread from Plan 03.
        // The PoC already calls SkipLast(1) at line 189 of ChatCopilotAgent.cs;
        // Plan 03 must preserve this in the ChatHistoryAgentThread-wrapped version.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 03: assert that the last message in the DB (current user message) is NOT present in the ChatHistoryAgentThread built for agent invocation. PoC SkipLast(1) must be preserved.");
    }

    // ---------------------------------------------------------------------------
    // AGT-02 Test 3: BuildAgentThread maps Bot -> AssistantRole and User -> UserRole
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void BuildAgentThread_MapsBotRoleToAssistant_AndUserRoleToUser()
    {
        // RED — asserts AuthorRole fidelity on ChatHistoryAgentThread messages.
        // The PoC maps Bot → AddAssistantMessage and User → AddUserMessage.
        // Plan 03 must preserve this mapping in the thread-wrapped version.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 03: assert CopilotChatMessage.AuthorRoles.Bot maps to AuthorRole.Assistant and AuthorRoles.User maps to AuthorRole.User inside the ChatHistoryAgentThread.");
    }
}
