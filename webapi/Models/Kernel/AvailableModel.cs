// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Models.Kernel;

/// <summary>
/// Represents an available LLM model that users can select.
/// </summary>
public class AvailableModel
{
    /// <summary>
    /// Unique identifier for this model configuration (e.g., "openai-gpt4o").
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// The AI service provider: "OpenAI", "AzureOpenAI".
    /// </summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>
    /// The model ID used by the provider (e.g., "gpt-4o", "gpt-35-turbo").
    /// </summary>
    public string ModelId { get; set; } = string.Empty;

    /// <summary>
    /// Display name shown in the UI.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Description of the model's capabilities.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Maximum context window size in tokens.
    /// </summary>
    public int MaxContextTokens { get; set; }

    /// <summary>
    /// Maximum output tokens the model can generate.
    /// </summary>
    public int MaxOutputTokens { get; set; }

    /// <summary>
    /// Whether the model supports vision/image input.
    /// </summary>
    public bool SupportsVision { get; set; }

    /// <summary>
    /// Cost tier indicator: "low", "medium", "high".
    /// </summary>
    public string CostTier { get; set; } = "medium";

    /// <summary>
    /// Whether this model requires a custom endpoint (e.g., Azure OpenAI).
    /// </summary>
    public bool RequiresEndpoint { get; set; }
}
