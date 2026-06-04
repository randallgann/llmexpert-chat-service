// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Wave 0 test scaffold for AGT-04
//
// AGT-04: Plugins registered on the per-user kernel BEFORE agent construction
//         remain visible and callable via agent.Kernel.Plugins after the kernel
//         is cloned inside ChatCopilotAgent.CreateAgentAsync.
//
// This verifies assumption A5 from RESEARCH.md: Kernel.Clone() preserves plugins.
// The test is RED — the plugin visibility assertion targets the cloned agentKernel
// which is internal to ChatCopilotAgent.CreateAgentAsync (private method).
// Plan 05 (ChatController feature-flag branch) verifies this end-to-end.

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
/// [Trait("Category","Phase5")] — RED until Plan 05 implements the ChatController branch.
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
    // AGT-04 Test 1: Plugin registered on live kernel is callable via agent's cloned kernel
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public void Plugin_RegisteredOnKernel_BeforeAgentConstruction_IsCallableViaAgent()
    {
        // Arrange — register a stub [KernelFunction] on the kernel before agent construction
        var mockChatService = Substitute.For<IChatCompletionService>();
        var kernel = BuildKernel(mockChatService);

        var stubPlugin = new StubPlugin();
        kernel.ImportPluginFromObject(stubPlugin, "StubPlugin");

        // Act — verify the plugin is on the kernel
        // The assertion below targets what SHOULD hold after Plan 05 wires up:
        //   1. RegisterFunctionsAsync (adds OpenAPI plugins)
        //   2. RegisterHostedFunctionsAsync (adds hosted plugins)
        //   3. agent = agentFactory.Create(kernel)  ← kernel.Clone() inside
        //   4. Assert agent.Kernel.Plugins count >= 1 and "StubPlugin" is present

        // The *current* state: ChatCopilotAgent clones the kernel internally so we
        // cannot inspect agent.Kernel.Plugins from outside (agentKernel is local var).
        // Plan 05 will expose this via the factory + public Kernel property.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 05: assert agent.Kernel.Plugins.Count >= 1 and agent.Kernel.Plugins.Contains(\"StubPlugin\") after RegisterFunctionsAsync/RegisterHostedFunctionsAsync run BEFORE agentFactory.Create(kernel). Verifies assumption A5: Kernel.Clone() propagates plugin registrations.");
    }
}
