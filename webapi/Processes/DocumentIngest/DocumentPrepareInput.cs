// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Processes.DocumentIngest;

/// <summary>
/// Event payload for the DocumentIngest process Start event.
/// All fields are primitive-only (byte[], string, Guid) — no form-file or stream types.
/// LocalRuntime serializes KernelProcessEvent.Data across step boundaries via JSON (Pitfall #4).
/// </summary>
internal sealed class DocumentPrepareInput
{
    /// <summary>Raw file bytes read from the uploaded form file before entering the process.</summary>
    public byte[] FileBytes { get; set; } = Array.Empty<byte>();

    /// <summary>Original file name from the uploaded form file.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Authenticated user ID from IAuthInfo.</summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>Context ID from the chat session (defaults to "default" when absent).</summary>
    public string ContextId { get; set; } = string.Empty;

    /// <summary>Chat session ID the document is being imported into.</summary>
    public Guid ChatId { get; set; }

    /// <summary>Memory name (DocumentMemoryName from PromptsOptions).</summary>
    public string MemoryName { get; set; } = string.Empty;

    /// <summary>Document ID (MemorySource.Id) used as the KernelMemory DocumentId.</summary>
    public string DocumentId { get; set; } = string.Empty;
}
