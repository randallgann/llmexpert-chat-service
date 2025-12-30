// Copyright (c) Microsoft. All rights reserved.

using System.ComponentModel.DataAnnotations;

namespace CopilotChat.WebApi.Options;

/// <summary>
/// Configuration options for xAI (Grok) provider.
/// xAI's API is compatible with OpenAI's API format, so we use the OpenAI connector with a custom base URL.
/// </summary>
public class XAIOptions
{
    /// <summary>
    /// Configuration section name.
    /// </summary>
    public const string PropertyName = "XAI";

    /// <summary>
    /// The xAI API key.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// The model ID to use for text generation (e.g., "grok-beta", "grok-2-1212").
    /// </summary>
    [Required]
    public string TextModel { get; set; } = "grok-beta";

    /// <summary>
    /// The base URL for the xAI API (OpenAI-compatible endpoint).
    /// </summary>
    [Required]
    public string BaseUrl { get; set; } = "https://api.x.ai/v1";

    /// <summary>
    /// Maximum tokens for text generation.
    /// </summary>
    public int MaxTokens { get; set; } = 131072;

    /// <summary>
    /// Temperature for text generation (0.0 to 2.0).
    /// </summary>
    public double Temperature { get; set; } = 0.7;
}
