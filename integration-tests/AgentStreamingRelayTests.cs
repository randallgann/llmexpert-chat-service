// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Wave 0 test scaffold for AGT-03
//
// AGT-03: ChatCopilotAgent streaming path relays cumulative content tokens via
//         IHubContext<MessageRelayHub> using "ReceiveMessageUpdate", and captures
//         TokenUsage metadata from the final streaming delta.
//
// These tests are RED by design — the agent's InvokeStreamingAsync path targets
// the ChatHistoryAgentThread overload which does not exist until Plan 03.
// The streaming assertions themselves are modeled after SignalRStreamingTests.cs.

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
/// AGT-03: Agent streaming relay tests.
/// All tests are [Trait("Category","Phase5")] and RED until Plan 03 implements the targets.
/// </summary>
public class AgentStreamingRelayTests
{
    // ---------------------------------------------------------------------------
    // Shared helpers (copied from SignalRStreamingTests.cs lines 169-190)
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

        // IHubContext mock chain (SignalRStreamingTests.cs lines 217-221)
        var mockClients = Substitute.For<IHubClients>();
        var mockClientProxy = Substitute.For<IClientProxy>();
        var mockHubContext = Substitute.For<IHubContext<MessageRelayHub>>();
        mockHubContext.Clients.Returns(mockClients);
        mockClients.Group(Arg.Any<string>()).Returns(mockClientProxy);

        // Assert — RED: ChatCopilotAgent.StreamAgentResponseAsync currently uses
        // agent.InvokeStreamingAsync(chatHistory, ...) (raw ChatHistory overload, PoC line 284).
        // Plan 03 must switch to the ChatHistoryAgentThread overload.
        // The ReceiveMessageUpdate assertion here targets the new thread-based path.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 03: assert mockClientProxy.Received(2).SendCoreAsync(\"ReceiveMessageUpdate\", ...) after InvokeStreamingAsync with ChatHistoryAgentThread overload returns two deltas. PoC uses raw chatHistory; Plan 03 switches to thread overload.");

        // Suppress CS1998 — intentional; async context for future await on ChatAsync
        await Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------
    // AGT-03 Test 2: Final delta TokenUsage metadata projected onto botMessage
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task Streaming_CapturesTokenUsageMetadata_OnFinalDelta()
    {
        // Arrange — final streaming delta carries Metadata["Usage"] per RESEARCH.md Pitfall #3.
        // The PoC (ChatCopilotAgent.cs:284-293) does NOT project token usage onto botMessage.
        // Plan 03 must add: if (streamingContent.Metadata?.ContainsKey("Usage") == true)
        //                       botMessage.TokenUsage = ...

        // Assert — RED: token usage projection not yet implemented in PoC.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 03: assert that when the final StreamingChatMessageContent delta carries Metadata[\"Usage\"], the completed botMessage.TokenUsage is non-null and populated. See RESEARCH.md Pitfall #3 (token usage on final streaming delta).");

        await Task.CompletedTask;
    }
}
