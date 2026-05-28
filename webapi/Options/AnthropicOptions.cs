// Copyright (c) Microsoft. All rights reserved.

using System.ComponentModel.DataAnnotations;

namespace CopilotChat.WebApi.Options;

/// <summary>
/// Configuration options for Anthropic (Claude) provider.
/// </summary>
public class AnthropicOptions
{
    /// <summary>
    /// Configuration section name.
    /// </summary>
    public const string PropertyName = "Anthropic";

    /// <summary>
    /// The Anthropic API key.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// The model ID to use for text generation (e.g., "claude-sonnet-4-5-20250929", "claude-opus-4-5-20251101").
    /// </summary>
    [Required]
    public string TextModel { get; set; } = "claude-sonnet-4-5-20250929";

    /// <summary>
    /// Maximum tokens for text generation.
    /// </summary>
    public int MaxTokens { get; set; } = 8192;

    /// <summary>
    /// Temperature for text generation (0.0 to 1.0).
    /// </summary>
    public double Temperature { get; set; } = 0.7;

    /// <summary>
    /// The API version to use.
    /// </summary>
    public string ApiVersion { get; set; } = "2023-06-01";
}
