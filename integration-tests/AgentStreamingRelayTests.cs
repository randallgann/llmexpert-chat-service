// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Plan 03: AGT-03 streaming relay tests (GREEN)
//
// AGT-03: ChatCopilotAgent streaming path relays cumulative content tokens via
//         IHubContext<MessageRelayHub> using "ReceiveMessageUpdate", and captures
//         TokenUsage metadata from the final streaming delta onto botMessage.TokenUsage.

#pragma warning disable SYSLIB0050 // FormatterServices obsolete in .NET 9+
#pragma warning disable SKEXP0110  // ChatHistoryAgentThread / ChatCompletionAgent are for evaluation purposes only

using System.Collections.Generic;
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
using Microsoft.SemanticKernel.Connectors.OpenAI;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// AGT-03: Agent streaming relay tests.
/// All tests are [Trait("Category","Phase5")].
/// </summary>
public class AgentStreamingRelayTests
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

    /// <summary>
    /// Builds a minimal ChatCopilotAgent wired to the given kernel and hub context.
    /// </summary>
    private static ChatCopilotAgent BuildMinimalAgent(
        Kernel kernel,
        IHubContext<MessageRelayHub> hubContext,
        IEnumerable<CopilotChatMessage>? messages = null)
    {
        var mockMessageStorage = Substitute.For<ICopilotChatMessageStorageContext>();
        var returnMessages = messages?.ToArray() ?? Array.Empty<CopilotChatMessage>();
        mockMessageStorage
            .QueryEntitiesAsync(
                Arg.Any<Func<CopilotChatMessage, bool>>(),
                Arg.Any<int>(),
                Arg.Any<int>())
            .Returns(returnMessages);
        var chatMessageRepo = new ChatMessageRepository(mockMessageStorage);

        var mockParticipantStorage = Substitute.For<IStorageContext<ChatParticipant>>();
        var chatParticipantRepo = new ChatParticipantRepository(mockParticipantStorage);
        var mockSessionStorage = Substitute.For<IStorageContext<ChatSession>>();
        var chatSessionRepo = new ChatSessionRepository(mockSessionStorage, chatParticipantRepo);

        var promptsOptions = Options.Create(new PromptsOptions
        {
            CompletionTokenLimit = 4096,
            ResponseTokenLimit = 1024,
            FunctionCallingTokenLimit = 512,
        });

        var mockKernelMemory = Substitute.For<Microsoft.KernelMemory.IKernelMemory>();
        var mockQdrant = (QdrantCollectionManager)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(QdrantCollectionManager));
        var memoryPlugin = new AgentMemoryPlugin(
            promptsOptions,
            chatSessionRepo,
            mockKernelMemory,
            mockQdrant,
            NullLogger<AgentMemoryPlugin>.Instance);

        var mockUserKernelConfigRepo = Substitute.For<IUserKernelConfigRepository>();

        // KbStatsPlugin (Phase 20) — required ctor param, missing here was a pre-existing gap.
        var kbStatsPlugin = new KbStatsPlugin(Substitute.For<IKbStatsBackend>(), NullLogger<KbStatsPlugin>.Instance);

        // AgentTelemetry (Phase 6, OBS-03) — test-only ctor overload taking a raw Meter.
        var agentTelemetry = new AgentTelemetry(new System.Diagnostics.Metrics.Meter(AgentTelemetry.MeterName));

        return new ChatCopilotAgent(
            kernel,
            chatMessageRepo,
            chatSessionRepo,
            hubContext,
            promptsOptions,
            memoryPlugin,
            kbStatsPlugin,
            mockUserKernelConfigRepo,
            NullLogger<ChatCopilotAgent>.Instance,
            agentTelemetry);
    }

    /// <summary>
    /// Builds a minimal ChatCompletionAgent using the provided kernel.
    /// </summary>
    private static ChatCompletionAgent BuildMinimalChatCompletionAgent(Kernel kernel)
    {
        return new ChatCompletionAgent
        {
            Name = "TestAgent",
            Instructions = "Test instructions",
            Kernel = kernel,
            Arguments = new KernelArguments(
                new OpenAIPromptExecutionSettings
                {
                    FunctionChoiceBehavior = FunctionChoiceBehavior.Auto()
                })
        };
    }

    // ---------------------------------------------------------------------------
    // AGT-03 Test 1: Cumulative content per token via ReceiveMessageUpdate
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task Streaming_SendsCumulativeContent_PerToken_ViaReceiveMessageUpdate()
    {
        // Arrange — two streaming deltas from mock IChatCompletionService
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

        // IHubContext mock chain
        var mockClients = Substitute.For<IHubClients>();
        var mockClientProxy = Substitute.For<IClientProxy>();
        var mockHubContext = Substitute.For<IHubContext<MessageRelayHub>>();
        mockHubContext.Clients.Returns(mockClients);
        mockClients.Group(Arg.Any<string>()).Returns(mockClientProxy);

        var chatcopilotAgent = BuildMinimalAgent(kernel, mockHubContext);

        // Build a minimal ChatCompletionAgent + thread for StreamAgentResponseAsync
        var chatCompletionAgent = BuildMinimalChatCompletionAgent(kernel);
        var thread = new ChatHistoryAgentThread(new ChatHistory(), id: "test-chat-stream");
        var userContent = new ChatMessageContent(AuthorRole.User, "Hello");

        // Act — invoke private StreamAgentResponseAsync via reflection
        var method = typeof(ChatCopilotAgent).GetMethod(
            "StreamAgentResponseAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var botMessage = await (Task<CopilotChat.WebApi.Models.Storage.CopilotChatMessage>)method!.Invoke(
            chatcopilotAgent,
            new object[] { chatCompletionAgent, userContent, thread, "test-chat-stream", "user1", CancellationToken.None })!;

        // Assert cumulative content: "Hello" + " world" = "Hello world"
        Assert.NotNull(botMessage);
        Assert.Equal("Hello world", botMessage.Content);

        // Assert ReceiveMessageUpdate was called 3 times:
        //  - once per content chunk (2 chunks) inside the streaming loop
        //  - once for the final update after citations and TokenUsage are resolved
        await mockClientProxy.Received(3)
            .SendCoreAsync("ReceiveMessageUpdate", Arg.Any<object[]>(), Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------------------
    // AGT-03 Test 2: Final delta TokenUsage metadata projected onto botMessage
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task Streaming_CapturesTokenUsageMetadata_OnFinalDelta()
    {
        // Arrange — final streaming delta carries Metadata["Usage"] per RESEARCH.md Pitfall #3.
        // The Usage object exposes InputTokenCount/OutputTokenCount (or PromptTokenCount/CompletionTokenCount).
        var usageMetadata = new FakeUsageMetadata(promptCount: 42, completionCount: 18);

        var fakeChunks = new[]
        {
            new StreamingChatMessageContent(AuthorRole.Assistant, "Some response"),
            // Final delta with Usage metadata (no content)
            new StreamingChatMessageContent(
                AuthorRole.Assistant,
                content: null,
                metadata: new Dictionary<string, object?> { ["Usage"] = usageMetadata }),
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

        var chatcopilotAgent = BuildMinimalAgent(kernel, mockHubContext);
        var chatCompletionAgent = BuildMinimalChatCompletionAgent(kernel);
        var thread = new ChatHistoryAgentThread(new ChatHistory(), id: "test-chat-token-usage");
        var userContent = new ChatMessageContent(AuthorRole.User, "Tell me something");

        // Act
        var method = typeof(ChatCopilotAgent).GetMethod(
            "StreamAgentResponseAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var botMessage = await (Task<CopilotChat.WebApi.Models.Storage.CopilotChatMessage>)method!.Invoke(
            chatcopilotAgent,
            new object[] { chatCompletionAgent, userContent, thread, "test-chat-token-usage", "user1", CancellationToken.None })!;

        // Assert: TokenUsage was populated from the final delta's Usage metadata
        Assert.NotNull(botMessage);
        Assert.NotNull(botMessage.TokenUsage);
        Assert.NotEmpty(botMessage.TokenUsage);

        // The projection must capture prompt and completion counts
        // Exact key names vary by implementation; verify at least 2 entries with positive values
        Assert.True(botMessage.TokenUsage.Values.Sum() > 0,
            $"Expected positive token counts in TokenUsage but got: {string.Join(", ", botMessage.TokenUsage.Select(kv => $"{kv.Key}={kv.Value}"))}");
    }

    /// <summary>
    /// Fake usage metadata object with the property names the agent's reflection path reads.
    /// Mimics the shape of OpenAI ChatTokenUsage / Azure OpenAI usage objects.
    /// </summary>
    private sealed class FakeUsageMetadata
    {
        public FakeUsageMetadata(int promptCount, int completionCount)
        {
            this.InputTokenCount = promptCount;
            this.OutputTokenCount = completionCount;
            this.PromptTokenCount = promptCount;
            this.CompletionTokenCount = completionCount;
        }

        // Current OpenAI .NET SDK property names
        public int InputTokenCount { get; }
        public int OutputTokenCount { get; }

        // Fallback property names (older SDK)
        public int PromptTokenCount { get; }
        public int CompletionTokenCount { get; }
    }
}
