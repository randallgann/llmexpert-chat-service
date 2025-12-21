// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Models.Kernel;

namespace CopilotChat.WebApi.Models.Request;

/// <summary>
/// Request model for creating a new kernel.
/// </summary>
public class CreateKernelRequest
{
    /// <summary>
    /// The context ID to associate with the kernel (e.g., channelId or other identifier).
    /// If not provided, a default context is used.
    /// </summary>
    public string? ContextId { get; set; }

    /// <summary>
    /// The human-readable name for this context (e.g., YouTube channel name).
    /// Used in the system description to help the LLM understand its context.
    /// </summary>
    public string? ContextName { get; set; }

    /// <summary>
    /// Options for the completion model.
    /// </summary>
    public LLMOptions? CompletionOptions { get; set; }

    /// <summary>
    /// Options for the embedding model.
    /// </summary>
    public LLMOptions? EmbeddingOptions { get; set; }

    /// <summary>
    /// List of enabled plugins for this kernel.
    /// </summary>
    public List<string>? EnabledPlugins { get; set; }

    /// <summary>
    /// Convert this request to a UserKernelConfig.
    /// </summary>
    /// <param name="userId">The user ID to associate with the config.</param>
    /// <returns>A UserKernelConfig object.</returns>
    public UserKernelConfig ToUserKernelConfig(string userId)
    {
        var contextId = this.ContextId ?? "default";
        var displayName = !string.IsNullOrEmpty(this.ContextName) ? this.ContextName : contextId;

        // Generate system description based on context
        string? systemDescription = null;
        if (contextId != "default")
        {
            systemDescription = $"This is a specialized AI assistant for the '{displayName}' YouTube channel. I have access to transcripts, video content, and information specific to this channel. I can answer questions about the videos, topics discussed, and insights from the channel content. When asked about my name or identity, I should identify as the AI assistant for the '{displayName}' channel. My knowledge is based on the video transcripts and metadata for this specific channel. Knowledge cutoff: {{{{$knowledgeCutoff}}}} / Current date: {{{{TimePlugin.Now}}}}.";
        }

        return new UserKernelConfig
        {
            UserId = userId,
            ContextId = contextId,
            ContextName = this.ContextName,
            SystemDescription = systemDescription,
            CreatedOn = DateTimeOffset.UtcNow,
            UpdatedOn = DateTimeOffset.UtcNow,
            Settings = new Dictionary<string, object>(),
            CompletionOptions = this.CompletionOptions ?? new LLMOptions(),
            EmbeddingOptions = this.EmbeddingOptions ?? new LLMOptions(),
            EnabledPlugins = this.EnabledPlugins ?? new List<string>(),
            ApiKeys = new Dictionary<string, string>(),
            ContextSettings = new Dictionary<string, object>()
        };
    }
}