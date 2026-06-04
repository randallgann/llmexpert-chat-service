// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Processes.DocumentIngest;

/// <summary>
/// Intermediate data POCO passed from PrepareDocumentStep to IngestDocumentStep.
/// All fields are JSON-serializable (primitive-only; no Stream) so the LocalRuntime
/// event bus can transport them across the step boundary without error.
/// IngestDocumentStep reconstructs the DocumentUploadRequest from these fields.
/// </summary>
internal sealed class PreparedDocumentData
{
    /// <summary>KernelMemory document ID.</summary>
    public string DocumentId { get; set; } = string.Empty;

    /// <summary>Resolved Qdrant collection name (e.g. cc_{userId}_{contextId}_memory).</summary>
    public string Index { get; set; } = string.Empty;

    /// <summary>Raw file bytes to be wrapped in a MemoryStream inside IngestDocumentStep.</summary>
    public byte[] FileBytes { get; set; } = Array.Empty<byte>();

    /// <summary>File name for the UploadedFile entry.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Chat ID tag value (MemoryTags.TagChatId).</summary>
    public string ChatId { get; set; } = string.Empty;

    /// <summary>Memory name tag value (MemoryTags.TagMemory).</summary>
    public string MemoryName { get; set; } = string.Empty;
}
