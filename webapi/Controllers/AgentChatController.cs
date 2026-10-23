// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json;
using CopilotChat.WebApi.Agents;
using CopilotChat.WebApi.Auth;
using CopilotChat.WebApi.Hubs;
using CopilotChat.WebApi.Models.Request;
using CopilotChat.WebApi.Models.Response;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.KbStats;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Services.KbStatsBackend;
using CopilotChat.WebApi.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.KernelMemory;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Controllers;

/// <summary>
/// Controller for testing the Agent Framework PoC.
/// This provides a parallel endpoint to compare with the traditional ChatController.
///
/// Route: POST /agent/chats/{chatId}/messages
///
/// This endpoint uses ChatCopilotAgent (Agent Framework) instead of ChatPlugin.
/// </summary>
[ApiController]
[Route("agent")]
public class AgentChatController : ControllerBase
{
    private readonly ILogger<AgentChatController> _logger;
    private readonly ServiceOptions _serviceOptions;

    public AgentChatController(
        ILogger<AgentChatController> logger,
        IOptions<ServiceOptions> serviceOptions)
    {
        this._logger = logger;
        this._serviceOptions = serviceOptions.Value;
    }

    /// <summary>
    /// Send a chat message using the Agent Framework PoC.
    /// This endpoint mirrors the traditional /chats/{chatId}/messages endpoint
    /// but uses the ChatCopilotAgent instead of ChatPlugin.
    /// </summary>
    /// <param name="kernelManager">The kernel manager for retrieving context-specific kernels.</param>
    /// <param name="messageRelayHubContext">Message Hub that performs the real time relay service.</param>
    /// <param name="chatSessionRepository">Repository of chat sessions.</param>
    /// <param name="chatMessageRepository">Repository of chat messages.</param>
    /// <param name="chatParticipantRepository">Repository of chat participants.</param>
    /// <param name="promptOptions">Prompt configuration options.</param>
    /// <param name="memoryClient">Kernel memory client.</param>
    /// <param name="qdrantCollectionManager">Qdrant collection manager.</param>
    /// <param name="userKernelConfigRepository">User kernel config repository.</param>
    /// <param name="authInfo">Auth info for the current request.</param>
    /// <param name="ask">The chat message request.</param>
    /// <param name="chatId">The chat session ID.</param>
    /// <returns>The chat response.</returns>
    /// <remarks>
    /// Sample request:
    ///
    ///     POST /agent/chats/{chatId}/messages
    ///     {
    ///        "input": "Your message here",
    ///        "variables": [],
    ///        "contextId": "default",
    ///        "images": [
    ///          { "url": "https://example.com/image.png" }
    ///        ]
    ///     }
    ///
    /// Note: Unlike the traditional endpoint, the `messageType` variable is NOT required
    /// for the agent endpoint. The agent handles message type implicitly.
    /// </remarks>
    [HttpPost("chats/{chatId:guid}/messages")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> ChatAsync(
        [FromServices] IKernelManager kernelManager,
        [FromServices] IHubContext<MessageRelayHub> messageRelayHubContext,
        [FromServices] ChatSessionRepository chatSessionRepository,
        [FromServices] ChatMessageRepository chatMessageRepository,
        [FromServices] ChatParticipantRepository chatParticipantRepository,
        [FromServices] IOptions<PromptsOptions> promptOptions,
        [FromServices] IKernelMemory memoryClient,
        [FromServices] QdrantCollectionManager qdrantCollectionManager,
        [FromServices] IUserKernelConfigRepository userKernelConfigRepository,
        [FromServices] IAuthInfo authInfo,
        [FromBody] Ask ask,
        [FromRoute] Guid chatId)
    {
        this._logger.LogInformation(
            "Agent chat message received for user {UserId}, chat {ChatId}",
            authInfo.UserId, chatId);

        string chatIdString = chatId.ToString();

        // Verify that the chat exists and that the user has access to it
        ChatSession? chat = null;
        if (!await chatSessionRepository.TryFindByIdAsync(chatIdString, callback: c => chat = c))
        {
            return this.NotFound("Failed to find chat session for the chatId specified.");
        }

        if (!await chatParticipantRepository.IsUserInChatAsync(authInfo.UserId, chatIdString))
        {
            return this.Forbid("User does not have access to the chatId specified.");
        }

        // Get the context ID
        string contextId = ask.ContextId ?? chat!.ContextId ?? "default";

        // Get the kernel for this user and context
        Kernel kernel = await kernelManager.GetUserKernelAsync(authInfo.UserId, contextId);
        this._logger.LogInformation(
            "Using kernel for user {UserId} with context {ContextId}",
            authInfo.UserId, contextId);

        // Create the memory plugin
        var memoryPluginLogger = this.HttpContext.RequestServices.GetRequiredService<ILogger<AgentMemoryPlugin>>();
        var memoryPlugin = new AgentMemoryPlugin(
            promptOptions,
            chatSessionRepository,
            memoryClient,
            qdrantCollectionManager,
            memoryPluginLogger);

        // Create the KbStats plugin (Phase 20: metadata queries)
        var kbStatsBackend = this.HttpContext.RequestServices.GetRequiredService<IKbStatsBackend>();
        var kbStatsPluginLogger = this.HttpContext.RequestServices.GetRequiredService<ILogger<KbStatsPlugin>>();
        var kbStatsPlugin = new KbStatsPlugin(kbStatsBackend, kbStatsPluginLogger);

        // Create the agent
        var agentLogger = this.HttpContext.RequestServices.GetRequiredService<ILogger<ChatCopilotAgent>>();
        var agentTelemetry = this.HttpContext.RequestServices.GetRequiredService<AgentTelemetry>();
        var agent = new ChatCopilotAgent(
            kernel,
            chatMessageRepository,
            chatSessionRepository,
            messageRelayHubContext,
            promptOptions,
            memoryPlugin,
            kbStatsPlugin,
            userKernelConfigRepository,
            agentLogger,
            agentTelemetry);

        try
        {
            using CancellationTokenSource? cts = this._serviceOptions.TimeoutLimitInS is not null
                ? new CancellationTokenSource(TimeSpan.FromSeconds((double)this._serviceOptions.TimeoutLimitInS))
                : null;

            var result = await agent.ChatAsync(
                ask.Input,
                authInfo.UserId,
                authInfo.Name,
                chatIdString,
                contextId,
                ask.Images,
                cancellationToken: cts?.Token ?? default);

            // Return the response in a format similar to the traditional endpoint
            var chatAskResult = new AskResult
            {
                Value = result.Content,
                Variables = new List<KeyValuePair<string, object?>>
                {
                    new("chatId", chatIdString),
                    new("userId", authInfo.UserId),
                    new("contextId", contextId),
                    new("agentFramework", true) // Flag to identify agent responses
                }
            };

            // Signal completion
            await messageRelayHubContext.Clients.Group(chatIdString)
                .SendAsync("ReceiveBotResponseStatus", chatIdString, null);

            return this.Ok(chatAskResult);
        }
        catch (OperationCanceledException)
        {
            this._logger.LogError("The agent chat operation timed out for chat {ChatId}.", chatIdString);
            return this.StatusCode(
                StatusCodes.Status504GatewayTimeout,
                "The agent chat operation timed out.");
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error processing agent chat for chat {ChatId}.", chatIdString);
            throw;
        }
    }

    /// <summary>
    /// Health check endpoint for the agent framework.
    /// Returns information about the agent implementation.
    /// </summary>
    [HttpGet("info")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult GetAgentInfo()
    {
        return this.Ok(new
        {
            Name = "ChatCopilotAgent",
            Framework = "Semantic Kernel Agent Framework",
            Version = "1.68.0",
            Status = "Proof of Concept",
            Description = "Agent-based chat implementation using ChatCompletionAgent",
            Features = new[]
            {
                "Automatic memory retrieval via tool calling",
                "Simplified orchestration",
                "Built-in function calling",
                "Multimodal support (images)"
            },
            Comparison = new
            {
                TraditionalEndpoint = "/chats/{chatId}/messages",
                AgentEndpoint = "/agent/chats/{chatId}/messages",
                Note = "Both endpoints can be used with the same chat sessions for comparison"
            }
        });
    }
}
