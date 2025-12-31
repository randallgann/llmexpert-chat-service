// Copyright (c) Microsoft. All rights reserved.

using System.Runtime.CompilerServices;
using System.Text;
using Anthropic.SDK;
using Anthropic.SDK.Messaging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace CopilotChat.WebApi.Services;

/// <summary>
/// Custom Anthropic Claude chat completion service that implements Semantic Kernel's IChatCompletionService.
/// </summary>
public sealed class AnthropicChatCompletionService : IChatCompletionService
{
    private readonly string _modelId;
    private readonly AnthropicClient _client;
    private readonly ILogger<AnthropicChatCompletionService>? _logger;

    /// <summary>
    /// Gets the attributes for the service.
    /// </summary>
    public IReadOnlyDictionary<string, object?> Attributes { get; }

    /// <summary>
    /// Initializes a new instance of the AnthropicChatCompletionService.
    /// </summary>
    /// <param name="modelId">The Anthropic model ID to use.</param>
    /// <param name="apiKey">The Anthropic API key.</param>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="logger">Optional logger.</param>
    public AnthropicChatCompletionService(
        string modelId,
        string apiKey,
        IHttpClientFactory httpClientFactory,
        ILogger<AnthropicChatCompletionService>? logger = null)
    {
        this._modelId = modelId;
        this._logger = logger;

        // Create Anthropic client with the provided API key
        this._client = new AnthropicClient(apiKey);

        // Set up attributes for the service
        this.Attributes = new Dictionary<string, object?>
        {
            { "ModelId", modelId },
            { "Provider", "Anthropic" }
        };
    }

    /// <summary>
    /// Gets chat message contents asynchronously.
    /// </summary>
    public async Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
        ChatHistory chatHistory,
        PromptExecutionSettings? executionSettings = null,
        Kernel? kernel = null,
        CancellationToken cancellationToken = default)
    {
        this._logger?.LogDebug("Getting chat completion from Anthropic with model: {ModelId}", this._modelId);

        var (systemMessage, messages) = ConvertChatHistory(chatHistory);

        var parameters = new MessageParameters
        {
            Model = this._modelId,
            Messages = messages,
            MaxTokens = GetMaxTokens(executionSettings),
            Temperature = GetTemperature(executionSettings),
            System = string.IsNullOrEmpty(systemMessage) ? null : [new SystemMessage(systemMessage)]
        };

        try
        {
            var response = await this._client.Messages.GetClaudeMessageAsync(parameters, cancellationToken);

            var content = ExtractTextContent(response);
            var result = new ChatMessageContent(AuthorRole.Assistant, content)
            {
                ModelId = this._modelId,
                Metadata = new Dictionary<string, object?>
                {
                    { "StopReason", response.StopReason },
                    { "InputTokens", response.Usage?.InputTokens },
                    { "OutputTokens", response.Usage?.OutputTokens }
                }
            };

            return [result];
        }
        catch (Exception ex)
        {
            this._logger?.LogError(ex, "Error getting chat completion from Anthropic");
            throw;
        }
    }

    /// <summary>
    /// Gets streaming chat message contents asynchronously.
    /// </summary>
    public async IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
        ChatHistory chatHistory,
        PromptExecutionSettings? executionSettings = null,
        Kernel? kernel = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        this._logger?.LogDebug("Getting streaming chat completion from Anthropic with model: {ModelId}", this._modelId);

        var (systemMessage, messages) = ConvertChatHistory(chatHistory);

        var parameters = new MessageParameters
        {
            Model = this._modelId,
            Messages = messages,
            MaxTokens = GetMaxTokens(executionSettings),
            Temperature = GetTemperature(executionSettings),
            System = string.IsNullOrEmpty(systemMessage) ? null : [new SystemMessage(systemMessage)],
            Stream = true
        };

        IAsyncEnumerable<MessageResponse>? streamResponse = null;

        try
        {
            streamResponse = this._client.Messages.StreamClaudeMessageAsync(parameters, cancellationToken);
        }
        catch (Exception ex)
        {
            this._logger?.LogError(ex, "Error initiating streaming chat completion from Anthropic");
            throw;
        }

        await foreach (var response in streamResponse.WithCancellation(cancellationToken))
        {
            if (response.Delta?.Text != null)
            {
                yield return new StreamingChatMessageContent(AuthorRole.Assistant, response.Delta.Text)
                {
                    ModelId = this._modelId
                };
            }
        }
    }

    /// <summary>
    /// Convert Semantic Kernel ChatHistory to Anthropic message format.
    /// Concatenates all system messages into a single system prompt since Anthropic
    /// only supports one system message, but the ChatPlugin adds multiple (system description,
    /// audience, user intent, memories).
    /// </summary>
    private static (string? SystemMessage, List<Message> Messages) ConvertChatHistory(ChatHistory chatHistory)
    {
        var systemMessages = new List<string>();
        var messages = new List<Message>();

        foreach (var message in chatHistory)
        {
            if (message.Role == AuthorRole.System)
            {
                // Collect all system messages to concatenate them
                if (!string.IsNullOrEmpty(message.Content))
                {
                    systemMessages.Add(message.Content);
                }
                continue;
            }

            var role = message.Role == AuthorRole.User ? RoleType.User : RoleType.Assistant;
            messages.Add(new Message(role, message.Content ?? string.Empty));
        }

        // Combine all system messages with double newlines to preserve structure
        var combinedSystemMessage = systemMessages.Count > 0
            ? string.Join("\n\n", systemMessages)
            : null;

        return (combinedSystemMessage, messages);
    }

    /// <summary>
    /// Extract text content from Anthropic response.
    /// </summary>
    private static string ExtractTextContent(MessageResponse response)
    {
        var sb = new StringBuilder();

        foreach (var content in response.Content)
        {
            if (content is Anthropic.SDK.Messaging.TextContent textContent)
            {
                sb.Append(textContent.Text);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Get max tokens from execution settings.
    /// </summary>
    private static int GetMaxTokens(PromptExecutionSettings? settings)
    {
        if (settings?.ExtensionData?.TryGetValue("max_tokens", out var maxTokens) == true)
        {
            if (maxTokens is int intValue)
            {
                return intValue;
            }

            if (maxTokens is long longValue)
            {
                return (int)longValue;
            }
        }

        return 8192; // Default max tokens for Anthropic
    }

    /// <summary>
    /// Get temperature from execution settings.
    /// </summary>
    private static decimal GetTemperature(PromptExecutionSettings? settings)
    {
        if (settings?.ExtensionData?.TryGetValue("temperature", out var temperature) == true)
        {
            if (temperature is double doubleValue)
            {
                return (decimal)doubleValue;
            }

            if (temperature is float floatValue)
            {
                return (decimal)floatValue;
            }

            if (temperature is decimal decimalValue)
            {
                return decimalValue;
            }
        }

        return 0.7m; // Default temperature
    }
}
