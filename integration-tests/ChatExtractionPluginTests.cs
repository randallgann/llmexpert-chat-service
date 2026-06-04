// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Wave 0 test scaffold for AGT-05
//
// AGT-05: Audience and intent extraction functions are promoted to [KernelFunction]s
//         on a new ChatExtractionPlugin. The functions must be discoverable via
//         KernelPluginFactory.CreateFromObject and resolvable by name.
//
// These tests are RED — ChatExtractionPlugin does not exist until Plan 04 creates it.
// Do NOT add a using/reference to the non-existent namespace.

using System.Threading.Tasks;
using Microsoft.SemanticKernel;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// AGT-05: ChatExtractionPlugin KernelFunction discoverability.
/// [Trait("Category","Phase5")] — RED until Plan 04 creates ChatExtractionPlugin.
/// </summary>
public class ChatExtractionPluginTests
{
    // ---------------------------------------------------------------------------
    // AGT-05 Test 1: ExtractAudienceAsync is exposed as a [KernelFunction]
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void ChatExtractionPlugin_ExposesAudienceExtraction_AsKernelFunction()
    {
        // Arrange + Act — RED: ChatExtractionPlugin does not exist yet.
        // Plan 04 will create webapi/Agents/ChatExtractionPlugin.cs with:
        //   [KernelFunction("ExtractAudienceAsync")]
        //   public Task<string> ExtractAudienceAsync(...)
        //
        // When Plan 04 ships, the test body becomes:
        //   var plugin = new ChatExtractionPlugin(...);
        //   var kernelPlugin = KernelPluginFactory.CreateFromObject(plugin);
        //   Assert.True(kernelPlugin.Contains("ExtractAudienceAsync"));
        Assert.Fail("Wave 0 scaffold — implemented by Plan 04: KernelPluginFactory.CreateFromObject(new ChatExtractionPlugin(...)) must resolve plugin[\"ExtractAudienceAsync\"]. ChatExtractionPlugin does not exist until Plan 04.");
    }

    // ---------------------------------------------------------------------------
    // AGT-05 Test 2: ExtractUserIntentAsync is exposed as a [KernelFunction]
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void ChatExtractionPlugin_ExposesIntentExtraction_AsKernelFunction()
    {
        // Arrange + Act — RED: ChatExtractionPlugin does not exist yet.
        // Plan 04 will create webapi/Agents/ChatExtractionPlugin.cs with:
        //   [KernelFunction("ExtractUserIntentAsync")]
        //   public Task<string> ExtractUserIntentAsync(...)
        //
        // When Plan 04 ships, the test body becomes:
        //   var plugin = new ChatExtractionPlugin(...);
        //   var kernelPlugin = KernelPluginFactory.CreateFromObject(plugin);
        //   Assert.True(kernelPlugin.Contains("ExtractUserIntentAsync"));
        Assert.Fail("Wave 0 scaffold — implemented by Plan 04: KernelPluginFactory.CreateFromObject(new ChatExtractionPlugin(...)) must resolve plugin[\"ExtractUserIntentAsync\"]. ChatExtractionPlugin does not exist until Plan 04.");
    }
}
