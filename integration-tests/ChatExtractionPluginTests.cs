// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Plan 04 GREEN tests for AGT-05
//
// AGT-05: Audience and intent extraction functions are promoted to [KernelFunction]s
//         on ChatExtractionPlugin.  These tests verify discoverability via
//         KernelPluginFactory.CreateFromObject.

using CopilotChat.WebApi.Agents;
using CopilotChat.WebApi.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// AGT-05: ChatExtractionPlugin KernelFunction discoverability.
/// [Trait("Category","Phase5")]
/// </summary>
public class ChatExtractionPluginTests
{
    // ---------------------------------------------------------------------------
    // Shared helpers
    // ---------------------------------------------------------------------------

    private static ChatExtractionPlugin CreatePlugin()
    {
        var promptOptions = new PromptsOptions
        {
            CompletionTokenLimit = 8192,
            ResponseTokenLimit = 1024,
            FunctionCallingTokenLimit = 512,
            KnowledgeCutoffDate = "April 2024",
            InitialBotMessage = "Hello",
            SystemDescription = "You are a helpful assistant.",
            SystemResponse = "Respond helpfully.",
            SystemIntent = "Identify the user intent.",
            SystemIntentContinuation = "Continue identifying the user intent.",
            SystemAudience = "Identify the audience.",
            SystemAudienceContinuation = "Continue identifying the audience.",
            MemoryIndexName = "chat-memory",
            DocumentMemoryName = "DocumentMemory",
            SystemCognitive = "Cognitive system prompt.",
            MemoryFormat = "Memory format.",
            MemoryAntiHallucination = "Anti-hallucination.",
            MemoryContinuation = "Memory continuation.",
            LongTermMemoryName = "LongTermMemory",
            LongTermMemoryExtraction = "Extract long-term memories.",
            WorkingMemoryName = "WorkingMemory",
            WorkingMemoryExtraction = "Extract working memories.",
        };

        var options = Options.Create(promptOptions);
        var logger = Substitute.For<ILogger<ChatExtractionPlugin>>();

        return new ChatExtractionPlugin(options, logger);
    }

    // ---------------------------------------------------------------------------
    // AGT-05 Test 1: ExtractAudienceAsync is exposed as a [KernelFunction]
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void ChatExtractionPlugin_ExposesAudienceExtraction_AsKernelFunction()
    {
        // Arrange
        var plugin = CreatePlugin();

        // Act — create a KernelPlugin from the ChatExtractionPlugin instance
        var kernelPlugin = KernelPluginFactory.CreateFromObject(plugin);

        // Assert — ExtractAudienceAsync is discoverable by the agent runtime
        Assert.True(
            kernelPlugin.Contains("ExtractAudienceAsync"),
            "Expected kernelPlugin to contain a function named 'ExtractAudienceAsync'.");
    }

    // ---------------------------------------------------------------------------
    // AGT-05 Test 2: ExtractUserIntentAsync is exposed as a [KernelFunction]
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void ChatExtractionPlugin_ExposesIntentExtraction_AsKernelFunction()
    {
        // Arrange
        var plugin = CreatePlugin();

        // Act — create a KernelPlugin from the ChatExtractionPlugin instance
        var kernelPlugin = KernelPluginFactory.CreateFromObject(plugin);

        // Assert — ExtractUserIntentAsync is discoverable by the agent runtime
        Assert.True(
            kernelPlugin.Contains("ExtractUserIntentAsync"),
            "Expected kernelPlugin to contain a function named 'ExtractUserIntentAsync'.");
    }
}
