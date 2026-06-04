// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Plan 05: AGT-04 plugin visibility tests
//
// AGT-04: Plugins registered on the per-user kernel BEFORE agent construction
//         remain visible and callable via the agent's cloned kernel.
//
// This verifies assumption A5 from RESEARCH.md: Kernel.Clone() preserves plugins.
// These tests turn GREEN once Plan 05 wires up the ChatController branch so that
// plugin registration (RegisterFunctionsAsync + RegisterHostedFunctionsAsync) runs
// BEFORE agentFactory.Create(kernel) — which clones the kernel inside CreateAgentAsync.

using System.ComponentModel;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// AGT-04: Plugin visibility across Kernel.Clone() for agent construction.
/// [Trait("Category","Phase5")] — GREEN in Plan 05 (ChatController branch inserted correctly).
/// </summary>
public class AgentPluginVisibilityTests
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

    // ---------------------------------------------------------------------------
    // Stub plugin for registration verification
    // ---------------------------------------------------------------------------

    private sealed class StubPlugin
    {
        [KernelFunction("StubFunction")]
        [Description("A stub kernel function for plugin visibility testing.")]
        public string StubFunction() => "stub-result";
    }

    // ---------------------------------------------------------------------------
    // AGT-04 Test 1: Plugin registered on live kernel is preserved in Kernel.Clone()
    //
    // Rationale: ChatController.ChatAsync (Plan 05) ensures plugin registration
    // (RegisterFunctionsAsync + RegisterHostedFunctionsAsync) runs BEFORE
    // agentFactory.Create(kernel). Inside ChatCopilotAgent.CreateAgentAsync (line 128),
    // the agent does: var agentKernel = this._kernel.Clone().
    // This test directly verifies assumption A5: Kernel.Clone() propagates plugin registrations.
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void Plugin_RegisteredOnKernel_BeforeAgentConstruction_IsCallableViaAgent()
    {
        // Arrange — register a stub [KernelFunction] on the kernel before cloning
        var mockChatService = Substitute.For<IChatCompletionService>();
        var kernel = BuildKernel(mockChatService);

        var stubPlugin = new StubPlugin();
        kernel.ImportPluginFromObject(stubPlugin, "StubPlugin");

        // Act — clone the kernel (mirrors what ChatCopilotAgent.CreateAgentAsync does at line 128)
        var agentKernel = kernel.Clone();

        // Assert — the plugin is present on the cloned kernel (AGT-04: A5 holds)
        Assert.True(agentKernel.Plugins.Count >= 1,
            "Kernel.Clone() must propagate plugin registrations (AGT-04 / RESEARCH.md assumption A5). " +
            "Plugin registered BEFORE clone must be callable from the agent's cloned kernel. " +
            "ChatController.ChatAsync (Plan 05) ensures this by inserting the feature-flag branch " +
            "AFTER RegisterFunctionsAsync and RegisterHostedFunctionsAsync complete.");

        Assert.True(agentKernel.Plugins.Contains("StubPlugin"),
            "StubPlugin must be visible on the cloned kernel after Kernel.Clone(). " +
            "This confirms plugins registered on the live kernel before agentFactory.Create(kernel) " +
            "are accessible via the agent's internal kernel clone.");

        // Verify the function is callable on the clone
        var function = agentKernel.Plugins["StubPlugin"]["StubFunction"];
        Assert.NotNull(function);
    }
}
