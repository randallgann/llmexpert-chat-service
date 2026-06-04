// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Wave 0 test scaffold for UseAgentOrchestration routing
//
// ChatController.ChatAsync must branch on ServiceOptions.UseAgentOrchestration:
//   - false → invoke legacy ChatPlugin path (kernel.InvokeAsync)
//   - true  → invoke agent path via IChatCopilotAgentFactory.Create(kernel)
//             AFTER both RegisterFunctionsAsync and RegisterHostedFunctionsAsync complete
//             (RESEARCH.md Pitfall #2 — plugin registration ordering for AGT-04).
//
// These tests are RED — ServiceOptions.UseAgentOrchestration and IChatCopilotAgentFactory
// do not exist until Plan 02 + Plan 05 create them.

using System.Threading.Tasks;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// UseAgentOrchestration routing tests for ChatController.
/// All tests are [Trait("Category","Phase5")] and RED until Plans 02 + 05 implement the flag and factory.
/// </summary>
public class ChatControllerRoutingTests
{
    // ---------------------------------------------------------------------------
    // Routing Test 1: UseAgentOrchestration=false invokes legacy ChatPlugin path
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task UseAgentOrchestration_False_InvokesLegacyChatPluginPath()
    {
        // Guard — ServiceOptions.UseAgentOrchestration does not exist until Plan 02.
        // When flag is false: ChatController.ChatAsync must call kernel.InvokeAsync
        // (the legacy ChatPlugin.Chat function path), and must NOT call
        // IChatCopilotAgentFactory.Create(kernel).
        Assert.Fail("Wave 0 scaffold — implemented by Plan 02 + Plan 05: with ServiceOptions.UseAgentOrchestration=false, assert kernel.InvokeAsync(chatFunction, ...) is reached and IChatCopilotAgentFactory.Create is NOT called. Verifies the feature-flag false branch leaves the legacy path unchanged.");

        await Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------
    // Routing Test 2: UseAgentOrchestration=true invokes agent path
    //                 AFTER RegisterFunctionsAsync + RegisterHostedFunctionsAsync
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task UseAgentOrchestration_True_InvokesAgentPath_AfterRegisterFunctionsAsync()
    {
        // Guard — ServiceOptions.UseAgentOrchestration does not exist until Plan 02.
        //         IChatCopilotAgentFactory does not exist until Plan 02.
        //
        // When flag is true: ChatController.ChatAsync must:
        //   1. Call RegisterFunctionsAsync(kernel, ...) FIRST
        //   2. Call RegisterHostedFunctionsAsync(kernel, ...) SECOND
        //   3. THEN call agentFactory.Create(kernel) — NOT before steps 1 + 2
        //   4. NOT call kernel.InvokeAsync(chatFunction, ...)
        //
        // This ordering is critical for AGT-04 (RESEARCH.md Pitfall #2):
        // the agent clones the kernel inside CreateAgentAsync; plugins must already
        // be registered on the live kernel before the clone happens.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 02 + Plan 05: with ServiceOptions.UseAgentOrchestration=true, assert agentFactory.Create(kernel) is called AFTER RegisterFunctionsAsync and RegisterHostedFunctionsAsync (Pitfall #2 ordering), and kernel.InvokeAsync is NOT called. Verifies the feature-flag true branch routes to agent path with correct plugin registration order.");

        await Task.CompletedTask;
    }
}
