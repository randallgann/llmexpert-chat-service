// Copyright (c) Microsoft. All rights reserved.

using System.Runtime.CompilerServices;
using System.Text.Json;
using CopilotChat.WebApi.Auth;
using CopilotChat.WebApi.Hubs;
using CopilotChat.WebApi.Models.Request;
using CopilotChat.WebApi.Models.Response;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.KbStats;
using CopilotChat.WebApi.Storage;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Agents;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using StreamingChatMessageContent = Microsoft.SemanticKernel.StreamingChatMessageContent;

namespace CopilotChat.WebApi.Agents;

/// <summary>
/// ChatCopilotAgent wraps the Semantic Kernel ChatCompletionAgent to provide
/// a simplified chat experience. This is a proof-of-concept implementation
/// for evaluating the Agent Framework as an alternative to the current ChatPlugin.
///
/// Key differences from ChatPlugin:
/// - Uses ChatCompletionAgent for orchestration instead of manual prompt construction
/// - Memory retrieval is exposed as a tool the agent can invoke when needed
/// - Audience and intent extraction are handled implicitly by the agent's reasoning
/// - Simpler code structure (~200 lines vs ~900 lines in ChatPlugin)
/// </summary>
public class ChatCopilotAgent
{
    private readonly Kernel _kernel;
    private readonly ChatMessageRepository _chatMessageRepository;
    private readonly ChatSessionRepository _chatSessionRepository;
    private readonly IHubContext<MessageRelayHub> _messageRelayHubContext;
    private readonly PromptsOptions _promptOptions;
    private readonly AgentMemoryPlugin _memoryPlugin;
    private readonly KbStatsPlugin _kbStatsPlugin;
    private readonly IUserKernelConfigRepository _userKernelConfigRepository;
    private readonly ILogger<ChatCopilotAgent> _logger;
    private readonly AgentTelemetry _agentTelemetry;

    public ChatCopilotAgent(
        Kernel kernel,
        ChatMessageRepository chatMessageRepository,
        ChatSessionRepository chatSessionRepository,
        IHubContext<MessageRelayHub> messageRelayHubContext,
        IOptions<PromptsOptions> promptOptions,
        AgentMemoryPlugin memoryPlugin,
        KbStatsPlugin kbStatsPlugin,
        IUserKernelConfigRepository userKernelConfigRepository,
        ILogger<ChatCopilotAgent> logger,
        AgentTelemetry agentTelemetry)
    {
        this._kernel = kernel;
        this._chatMessageRepository = chatMessageRepository;
        this._chatSessionRepository = chatSessionRepository;
        this._messageRelayHubContext = messageRelayHubContext;
        this._promptOptions = promptOptions.Value;
        this._memoryPlugin = memoryPlugin;
        this._kbStatsPlugin = kbStatsPlugin;
        this._userKernelConfigRepository = userKernelConfigRepository;
        this._logger = logger;
        this._agentTelemetry = agentTelemetry;
    }

    /// <summary>
    /// Process a chat message using the Agent Framework.
    /// This is the main entry point, equivalent to ChatPlugin.ChatAsync.
    /// </summary>
    public async Task<CopilotChatMessage> ChatAsync(
        string message,
        string userId,
        string userName,
        string chatId,
        string contextId,
        List<ImageReference>? images = null,
        IReadOnlyCollection<string>? contentIds = null,
        CancellationToken cancellationToken = default)
    {
        this._logger.LogInformation(
            "ChatCopilotAgent.ChatAsync started for user {UserId}, chat {ChatId}, context {ContextId}",
            userId, chatId, contextId);

        // TC3: restrict this request's transcript searches (the automatic one below and any the model makes)
        // on this request's memory plugin. Null leaves them unrestricted.
        this._memoryPlugin.RestrictTranscriptSearch(contentIds);

        // Get the chat session
        ChatSession? chatSession = null;
        if (!await this._chatSessionRepository.TryFindByIdAsync(chatId, callback: v => chatSession = v))
        {
            throw new ArgumentException($"Chat session {chatId} not found.");
        }

        // Save the user message
        await this.UpdateBotResponseStatusOnClientAsync(chatId, "Saving user message", cancellationToken);
        var userMessage = await this.SaveUserMessageAsync(message, userId, userName, chatId, cancellationToken);

        // Get system description (from kernel config or chat session)
        var systemDescription = await this.GetSystemDescriptionAsync(chatSession!, userId, contextId);

        // Retrieve memory with the server-trusted ids before the model runs, so the answer is grounded
        // and cited even when the model never calls Memory.SearchMemories (issue #2).
        await this.UpdateBotResponseStatusOnClientAsync(chatId, "Searching memories", cancellationToken);
        var retrievedContext = await this.PreRetrieveMemoriesAsync(message, chatId, userId, contextId);

        // Build the agent with memory plugin
        var agent = await this.CreateAgentAsync(systemDescription, chatId, userId, contextId, retrievedContext, cancellationToken);

        // Build agent thread from previous messages (rehydrates ChatHistory from DB)
        var thread = await this.BuildAgentThreadAsync(chatId, cancellationToken);

        // Prepare the current user message with optional images
        await this.UpdateBotResponseStatusOnClientAsync(chatId, "Processing message", cancellationToken);
        var userContent = this.CreateUserMessageContent(message, images);

        // Stream the agent response using the thread overload
        await this.UpdateBotResponseStatusOnClientAsync(chatId, "Generating response", cancellationToken);
        var botMessage = await this.StreamAgentResponseAsync(agent, userContent, thread, chatId, userId, cancellationToken);

        // Save the bot response
        await this.UpdateBotResponseStatusOnClientAsync(chatId, "Saving response", cancellationToken);
        await this._chatMessageRepository.UpsertAsync(botMessage);

        this._logger.LogInformation(
            "ChatCopilotAgent.ChatAsync completed for chat {ChatId}, response length: {Length}",
            chatId, botMessage.Content.Length);

        return botMessage;
    }

    private async Task<string> PreRetrieveMemoriesAsync(string message, string chatId, string userId, string contextId)
    {
        string retrievedContext;
        try
        {
            retrievedContext = await this._memoryPlugin.SearchMemoriesAsync(message, chatId, userId, contextId);
        }
#pragma warning disable CA1031 // A failed pre-retrieval must not fail the turn; the model can still search or answer.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // The plugin already catches its own failures; this keeps a turn answering if it ever does not.
            this._logger.LogWarning(ex, "ChatCopilotAgent pre-retrieval failed for chat {ChatId}", chatId);
            retrievedContext = string.Empty;
        }

        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation(
                "ChatCopilotAgent pre-retrieval for chat {ChatId}: {CitationCount} citable sources",
                chatId, this._memoryPlugin.LastCitationMap.Count);
        }

        return retrievedContext;
    }

    private async Task<ChatCompletionAgent> CreateAgentAsync(
        string systemDescription,
        string chatId,
        string userId,
        string contextId,
        string retrievedContext,
        CancellationToken cancellationToken)
    {
        // Clone the kernel and add the memory plugin
        var agentKernel = this._kernel.Clone();
        agentKernel.ImportPluginFromObject(this._memoryPlugin, "Memory");

        // Phase 20: Import KbStats plugin for metadata queries (count, title lookup, recency).
        // Guard against duplicate import on cached/re-cloned kernels (Pitfall 1 — T-20-13).
        // Import ONLY on the cloned agentKernel, not the shared this._kernel.
        if (!agentKernel.Plugins.Contains("KbStats"))
        {
            agentKernel.ImportPluginFromObject(this._kbStatsPlugin, "KbStats");
        }

        // Build agent instructions that include context for tool usage
        var instructions = this.BuildAgentInstructions(systemDescription, chatId, userId, contextId, retrievedContext);

        // Create the ChatCompletionAgent
#pragma warning disable SKEXP0110 // Type is for evaluation purposes only
        var agent = new ChatCompletionAgent
        {
            Name = "ChatCopilot",
            Instructions = instructions,
            Kernel = agentKernel,
            Arguments = new KernelArguments(
                new OpenAIPromptExecutionSettings
                {
                    MaxTokens = this._promptOptions.ResponseTokenLimit,
                    Temperature = this._promptOptions.ResponseTemperature,
                    TopP = this._promptOptions.ResponseTopP,
                    FunctionChoiceBehavior = FunctionChoiceBehavior.Auto()
                })
        };
#pragma warning restore SKEXP0110

        return agent;
    }

    private string BuildAgentInstructions(string systemDescription, string chatId, string userId, string contextId, string? retrievedContext = null)
    {
        // With nothing retrieved the instructions are exactly what they were before the pre-retrieval.
        var hasContext = !string.IsNullOrWhiteSpace(retrievedContext);
        var searchRule = hasContext
            ? "1. Relevant context for this question has already been retrieved (at the end of these instructions).\n" +
              "   Call the Memory.SearchMemories tool again only if that context does not answer the question."
            : "1. If the user's question might benefit from context from previous conversations, documents,\n" +
              "   or video transcripts, use the Memory.SearchMemories tool to find relevant information.";
        var contextBlock = hasContext
            ? "Relevant context already retrieved for this question (cite it when you use it):\n" +
              retrievedContext!.TrimEnd() + "\n\n"
            : string.Empty;

        return $"""
            {systemDescription}

            You are a helpful AI assistant. When answering questions:

            {searchRule}
               Pass the following parameters:
               - query: A search query describing what information you need
               - chatId: {chatId}
               - userId: {userId}
               - contextId: {contextId}

            2. If you find relevant memories or documents, incorporate that information into your response
               and cite sources when appropriate.

            3. If no relevant memories are found, answer based on your general knowledge.

            4. Use the Memory.GetCurrentDateTime tool if you need the current date and time.

            5. For knowledge-base catalog questions, use the KbStats tools — these answer from metadata
               directly (no vector search needed) and are more accurate for catalog queries:

               KbStats.GetVideoCount — call this for questions like "how many videos do you have?",
               "how many transcripts?", "what is your content count?".
               Parameters:
               - userId: {userId}
               - contextId: {contextId}

               KbStats.FindVideoByTitle — call this for questions like "do you have a video called X?",
               "is there a video about X?", "find me a video on X".
               Parameters:
               - userId: {userId}
               - contextId: {contextId}
               - titleQuery: the title keyword or phrase the user mentioned

               KbStats.GetRecentVideos — call this for questions like "what is the most recent video?",
               "what was added this month?", "what is the newest video?".
               Parameters:
               - userId: {userId}
               - contextId: {contextId}
               - recencyType: "published" (by publication date) or "added" (by library add date)
               - limit: number of results (default 3)

            {contextBlock}Current date: {DateTime.Now:yyyy-MM-dd}
            Knowledge cutoff: {this._promptOptions.KnowledgeCutoffDate}
            """;
    }

    private async Task<ChatHistoryAgentThread> BuildAgentThreadAsync(string chatId, CancellationToken cancellationToken)
    {
        var chatHistory = new ChatHistory();
        var messages = await this._chatMessageRepository.FindByChatIdAsync(chatId, 0, 50);

        // Add messages in chronological order (oldest first), excluding the most recent (current) message
        foreach (var msg in messages.Reverse().SkipLast(1))
        {
            if (msg.Type == CopilotChatMessage.ChatMessageType.Document)
            {
                continue;
            }

            if (msg.AuthorRole == CopilotChatMessage.AuthorRoles.Bot)
            {
                chatHistory.AddAssistantMessage(msg.Content);
            }
            else
            {
                chatHistory.AddUserMessage(msg.Content);
            }
        }

#pragma warning disable SKEXP0110 // Type is for evaluation purposes only
        return new ChatHistoryAgentThread(chatHistory, id: chatId);
#pragma warning restore SKEXP0110
    }

    private ChatMessageContent CreateUserMessageContent(string message, List<ImageReference>? images)
    {
        if (images == null || images.Count == 0)
        {
            return new ChatMessageContent(AuthorRole.User, message);
        }

        // Create multimodal content with text and images
        var contentItems = new ChatMessageContentItemCollection
        {
            new TextContent(message)
        };

        foreach (var image in images)
        {
            if (string.IsNullOrEmpty(image.Url))
            {
                continue;
            }

            try
            {
                if (image.Url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    var commaIndex = image.Url.IndexOf(',');
                    if (commaIndex > 0)
                    {
                        var mimeType = image.MimeType;
                        if (string.IsNullOrEmpty(mimeType))
                        {
                            var headerPart = image.Url.Substring(5, commaIndex - 5);
                            var semiIndex = headerPart.IndexOf(';');
                            mimeType = semiIndex > 0 ? headerPart.Substring(0, semiIndex) : headerPart;
                        }

                        var base64Data = image.Url.Substring(commaIndex + 1);
                        var imageBytes = Convert.FromBase64String(base64Data);
                        contentItems.Add(new ImageContent(imageBytes, mimeType));
                    }
                }
                else
                {
                    contentItems.Add(new ImageContent(new Uri(image.Url)));
                }
            }
            catch (Exception ex)
            {
                this._logger.LogWarning(ex, "Failed to process image: {Url}", image.Url);
            }
        }

        return new ChatMessageContent(AuthorRole.User, contentItems);
    }

    private async Task<CopilotChatMessage> StreamAgentResponseAsync(
        ChatCompletionAgent agent,
        ChatMessageContent userContent,
        ChatHistoryAgentThread thread,
        string chatId,
        string userId,
        CancellationToken cancellationToken)
    {
        // OBS-03 (D-04/D-05): time the whole turn and capture token counts into outer-scope
        // locals so they're available in `finally` even on cancellation/exception. The chat
        // completion here is NOT a KernelFunction (ChatCompletionAgent.InvokeStreamingAsync
        // calls IChatCompletionService directly) so SK-core metrics never cover this span —
        // this custom meter is the only source of turn-level telemetry for the agent path.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int? promptTokens = null;
        int? completionTokens = null;
        string? provider = null;
        string? modelId = null;

        try
        {
            // Create the bot message to stream to
            var botMessage = CopilotChatMessage.CreateBotResponseMessage(
                chatId,
                string.Empty,
                "Agent Framework PoC",
                this._memoryPlugin.LastCitationMap.Values,
                null);

            // Send initial message to client
            await this._messageRelayHubContext.Clients.Group(chatId)
                .SendAsync("ReceiveMessage", chatId, userId, botMessage, cancellationToken);

#pragma warning disable SKEXP0110 // Type is for evaluation purposes only
            // Stream the response using the thread overload — thread records user+assistant messages automatically
            await foreach (StreamingChatMessageContent streamingContent in agent.InvokeStreamingAsync(new[] { userContent }, thread, cancellationToken: cancellationToken))
            {
                if (streamingContent.Content != null)
                {
                    botMessage.Content += streamingContent.Content;
                    await this._messageRelayHubContext.Clients.Group(chatId)
                        .SendAsync("ReceiveMessageUpdate", botMessage, cancellationToken);
                }

                // Capture TokenUsage from the final delta's Metadata (RESEARCH.md Pitfall #3).
                // Provider-agnostic: use reflection to read InputTokenCount/OutputTokenCount
                // (current OpenAI .NET SDK names) with fallback to PromptTokenCount/CompletionTokenCount.
                if (streamingContent.Metadata is { } meta && meta.TryGetValue("Usage", out var usageObj) && usageObj is not null)
                {
                    var usageType = usageObj.GetType();
                    var promptCount = TryGetTokenCountProperty(usageType, usageObj, "InputTokenCount")
                                      ?? TryGetTokenCountProperty(usageType, usageObj, "PromptTokenCount")
                                      ?? 0;
                    var completionCount = TryGetTokenCountProperty(usageType, usageObj, "OutputTokenCount")
                                          ?? TryGetTokenCountProperty(usageType, usageObj, "CompletionTokenCount")
                                          ?? 0;

                    if (promptCount > 0 || completionCount > 0)
                    {
                        // Prompt and completion as two keys, the TokenUtils.SemanticFunctions names the legacy
                        // ChatPlugin path uses: metaPromptTemplate (input) and responseCompletion (output).
                        // Both keys are always written, a missing count as 0 (issue #15).
                        botMessage.TokenUsage = new Dictionary<string, int>
                        {
                            ["metaPromptTemplate"] = promptCount,
                            ["responseCompletion"] = completionCount,
                        };

                        // OBS-03 (D-04/D-05): also capture into outer-scope locals for RecordTurn.
                        promptTokens = promptCount;
                        completionTokens = completionCount;
                    }
                }

                // OBS-03 (A2): cheapest available model-id source — the streaming delta's own
                // ModelId, when present, without any extra DB/service call in the hot path.
                if (modelId is null && !string.IsNullOrEmpty(streamingContent.ModelId))
                {
                    modelId = streamingContent.ModelId;
                }
            }
#pragma warning restore SKEXP0110

            // Citations from the pre-retrieval and any tool call the model made (the map accumulates)
            if (this._memoryPlugin.LastCitationMap.Count > 0)
            {
                botMessage.Citations = this._memoryPlugin.LastCitationMap.Values.ToList();
            }

            // Send final update
            await this._messageRelayHubContext.Clients.Group(chatId)
                .SendAsync("ReceiveMessageUpdate", botMessage, cancellationToken);

            return botMessage;
        }
        finally
        {
            sw.Stop();
            this._agentTelemetry.RecordTurn(sw.Elapsed.TotalSeconds, provider, modelId, promptTokens, completionTokens);
        }
    }

    /// <summary>
    /// Provider-agnostic helper: reads an integer property from a usage metadata object by name.
    /// Returns null if the property does not exist on the type.
    /// Used to project streaming token usage metadata onto botMessage.TokenUsage without
    /// introducing a hard dependency on any specific OpenAI .NET SDK type.
    /// </summary>
    private static int? TryGetTokenCountProperty(Type type, object instance, string propertyName)
    {
        var prop = type.GetProperty(propertyName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        if (prop == null || !typeof(int).IsAssignableFrom(prop.PropertyType))
        {
            return null;
        }

        return (int?)prop.GetValue(instance);
    }

    private async Task<string> GetSystemDescriptionAsync(ChatSession chatSession, string userId, string contextId)
    {
        // Try kernel-specific system description first
        var userKernelConfig = await this._userKernelConfigRepository.GetConfigAsync(userId, contextId);

        if (!string.IsNullOrEmpty(userKernelConfig?.SafeSystemDescription))
        {
            return userKernelConfig.SafeSystemDescription;
        }

        // Fall back to chat session system description
        return chatSession.SafeSystemDescription;
    }

    private async Task<CopilotChatMessage> SaveUserMessageAsync(
        string message,
        string userId,
        string userName,
        string chatId,
        CancellationToken cancellationToken)
    {
        var chatMessage = new CopilotChatMessage(
            userId,
            userName,
            chatId,
            message,
            string.Empty,
            null,
            CopilotChatMessage.AuthorRoles.User,
            CopilotChatMessage.ChatMessageType.Message);

        await this._chatMessageRepository.CreateAsync(chatMessage);
        return chatMessage;
    }

    private async Task UpdateBotResponseStatusOnClientAsync(
        string chatId,
        string status,
        CancellationToken cancellationToken)
    {
        await this._messageRelayHubContext.Clients.Group(chatId)
            .SendAsync("ReceiveBotResponseStatus", chatId, status, cancellationToken);
    }
}
