// Copyright (c) Microsoft. All rights reserved.

using System.ComponentModel.DataAnnotations;

namespace CopilotChat.WebApi.Options;

/// <summary>
/// Configuration options for Google AI (Gemini) provider.
/// </summary>
public class GoogleAIOptions
{
    /// <summary>
    /// Configuration section name.
    /// </summary>
    public const string PropertyName = "GoogleAI";

    /// <summary>
    /// The Google AI API key.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// The model ID to use for text generation (e.g., "gemini-1.5-pro", "gemini-1.5-flash").
    /// </summary>
    [Required]
    public string TextModel { get; set; } = "gemini-1.5-pro";

    /// <summary>
    /// The model ID to use for embeddings (e.g., "text-embedding-004").
    /// </summary>
    public string EmbeddingModel { get; set; } = "text-embedding-004";

    /// <summary>
    /// Maximum tokens for text generation.
    /// </summary>
    public int MaxTokens { get; set; } = 8192;

    /// <summary>
    /// Temperature for text generation (0.0 to 2.0).
    /// </summary>
    public double Temperature { get; set; } = 0.7;
}
