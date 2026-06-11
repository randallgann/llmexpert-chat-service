// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json.Serialization;

namespace CopilotChat.WebApi.Models.Request;

/// <summary>
/// Request model for importing content data into memory.
/// Replaces ImportTranscriptRequest with content-type-agnostic field names.
/// </summary>
public class ImportContentRequest
{
    /// <summary>
    /// The user ID who owns the content.
    /// </summary>
    [JsonPropertyName("userId")]
    public string UserId { get; set; } = string.Empty;

    /// <summary>
    /// The context identifier for Qdrant collection naming (folder slug, channel ID, or widget slug).
    /// </summary>
    [JsonPropertyName("channelId")]
    public string ChannelId { get; set; } = string.Empty;

    /// <summary>
    /// The content source ID (unique identifier for the content being imported).
    /// </summary>
    [JsonPropertyName("contentId")]
    public string ContentId { get; set; } = string.Empty;

    /// <summary>
    /// The title of the content.
    /// </summary>
    [JsonPropertyName("contentTitle")]
    public string ContentTitle { get; set; } = string.Empty;

    /// <summary>
    /// The source URL or URI of the content.
    /// </summary>
    [JsonPropertyName("contentUrl")]
    public string ContentUrl { get; set; } = string.Empty;

    /// <summary>
    /// The type of content being imported (e.g., "youtube", "upload", "url").
    /// </summary>
    [JsonPropertyName("sourceType")]
    public string SourceType { get; set; } = "unknown";

    /// <summary>
    /// The human-readable channel or source name (e.g. "My Tech Channel", "Uploads").
    /// Used as the "channel_name" Qdrant payload tag. Null-safe — tag is only written if non-empty.
    /// </summary>
    [JsonPropertyName("channelName")]
    public string? ChannelName { get; set; }

    /// <summary>
    /// ISO 8601 date string for the content publication or library-add date.
    /// Used as the "upload_date" Qdrant payload tag. Falls back to createdAt for documents.
    /// </summary>
    [JsonPropertyName("uploadDate")]
    public string? UploadDate { get; set; }

    /// <summary>
    /// The content segments to import.
    /// </summary>
    [JsonPropertyName("segments")]
    public List<ContentSegment> Segments { get; set; } = new();
}

/// <summary>
/// Represents a segment of content with timing or position information.
/// </summary>
public class ContentSegment
{
    /// <summary>
    /// The text content of the segment.
    /// </summary>
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// The start time/position of the segment in seconds.
    /// </summary>
    [JsonPropertyName("startTime")]
    public double StartTime { get; set; }

    /// <summary>
    /// The end time/position of the segment in seconds.
    /// </summary>
    [JsonPropertyName("endTime")]
    public double EndTime { get; set; }
}
