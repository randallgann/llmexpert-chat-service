// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json.Serialization;

namespace CopilotChat.WebApi.Models.Request;

/// <summary>
/// Represents an image reference for multimodal chat messages.
/// Supports both URL references and base64-encoded data URIs.
/// </summary>
public class ImageReference
{
    /// <summary>
    /// The URL of the image. Can be:
    /// - A public HTTP/HTTPS URL (e.g., "https://example.com/image.png")
    /// - A data URI with base64 encoding (e.g., "data:image/png;base64,...")
    /// </summary>
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Optional alternative text description for the image.
    /// Used for accessibility and as fallback if the image cannot be processed.
    /// </summary>
    [JsonPropertyName("altText")]
    public string? AltText { get; set; }

    /// <summary>
    /// Optional MIME type of the image (e.g., "image/png", "image/jpeg").
    /// If not provided, it will be inferred from the URL or data URI.
    /// </summary>
    [JsonPropertyName("mimeType")]
    public string? MimeType { get; set; }
}
