// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Models.Kernel;

namespace CopilotChat.WebApi.Options;

/// <summary>
/// Configuration options for available LLM models.
/// </summary>
public class AvailableModelsOptions
{
    /// <summary>
    /// Configuration section name.
    /// </summary>
    public const string PropertyName = "AvailableModels";

    /// <summary>
    /// List of available models that users can select.
    /// </summary>
    public List<AvailableModel> Models { get; set; } = new();

    /// <summary>
    /// The default model ID to use when no user preference is set.
    /// </summary>
    public string DefaultModelId { get; set; } = "openai-gpt4o";
}
