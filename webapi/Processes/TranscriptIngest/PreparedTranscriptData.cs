// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Processes.TranscriptIngest;

/// <summary>
/// Intermediate data POCO passed from PrepareTranscriptStep to IngestTranscriptStep.
/// All fields are JSON-serializable (primitive-only; no Stream) so the LocalRuntime
/// event bus can transport them across the step boundary without error (Pitfall #4 mitigation).
/// IngestTranscriptStep reconstructs the DocumentUploadRequest from these fields.
/// Tags are pre-formatted by PrepareTranscriptStep and stored as a dictionary.
/// </summary>
internal sealed class PreparedTranscriptData
{
    /// <summary>KernelMemory document ID.</summary>
    public string DocumentId { get; set; } = string.Empty;

    /// <summary>Resolved Qdrant collection name (e.g. cc_{userId}_{channelId}_default).</summary>
    public string Index { get; set; } = string.Empty;

    /// <summary>File name for the UploadedFile entry (e.g. transcript_{videoId}_{000}.txt).</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>UTF-8 encoded content bytes to be wrapped in a MemoryStream inside IngestTranscriptStep.</summary>
    public byte[] ContentBytes { get; set; } = Array.Empty<byte>();

    /// <summary>
    /// Pre-formatted tag key-value pairs assembled by PrepareTranscriptStep.
    /// Keys are verbatim from TranscriptImportController.cs:147-155:
    ///   user_id, channel_id, video_id, video_title, video_url,
    ///   start_time, end_time, content_type, import_id.
    /// </summary>
    public Dictionary<string, string> Tags { get; set; } = new();
}
