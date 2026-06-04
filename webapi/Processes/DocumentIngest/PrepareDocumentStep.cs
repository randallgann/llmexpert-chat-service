// Copyright (c) Microsoft. All rights reserved.

#pragma warning disable SKEXP0080 // KernelProcessStep is for evaluation purposes only

using CopilotChat.WebApi.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Processes.DocumentIngest;

/// <summary>
/// Step 1 of the DocumentIngest process.
/// Ensures the user-specific Qdrant "memory" collection exists, then assembles
/// a <see cref="PreparedDocumentData"/> from the incoming <see cref="DocumentPrepareInput"/>.
/// The stream is NOT opened here — bytes are forwarded as-is to keep the intermediate
/// payload JSON-serializable across the LocalRuntime step boundary (Pitfall #4).
/// </summary>
public sealed class PrepareDocumentStep : KernelProcessStep
{
    /// <summary>
    /// Prepares the document for ingestion.
    /// Resolves QdrantCollectionManager from the per-user kernel's service container,
    /// ensures the "memory" collection exists, and returns a <see cref="PreparedDocumentData"/>
    /// carrying the resolved collection name and file bytes.
    /// Tag keys are copied verbatim from DocumentController.ImportDocumentAsync:
    ///   MemoryTags.TagChatId = "chatid"
    ///   MemoryTags.TagMemory  = "memory"
    /// </summary>
    /// <param name="context">Step execution context (provided by LocalRuntime).</param>
    /// <param name="kernel">Per-user Kernel; services provide QdrantCollectionManager.</param>
    /// <param name="input">Event payload from the Start event.</param>
    /// <returns>Serializable intermediate data for IngestDocumentStep.</returns>
    [KernelFunction]
    public async ValueTask<PreparedDocumentData> PrepareAsync(
        KernelProcessStepContext context,
        Kernel kernel,
        DocumentPrepareInput input)
    {
        // Use IQdrantCollectionManager (interface) to allow test mocking without Qdrant infrastructure.
        var qdrantCollectionManager = kernel.Services.GetRequiredService<IQdrantCollectionManager>();

        // Ensure the user-specific "memory" collection exists (dual-collection arch: documents use "memory" type).
        await qdrantCollectionManager.EnsureCollectionExistsAsync(input.UserId, input.ContextId, "memory");
        string collectionName = qdrantCollectionManager.GetCollectionNameString(input.UserId, input.ContextId, "memory");

        // Tags copied verbatim from KernelMemoryClientExtensions.StoreDocumentAsync:
        //   uploadRequest.Tags.Add(MemoryTags.TagChatId, chatId);  -> "chatid"
        //   uploadRequest.Tags.Add(MemoryTags.TagMemory, memoryName); -> "memory"
        return new PreparedDocumentData
        {
            DocumentId = input.DocumentId,
            Index = collectionName,
            FileBytes = input.FileBytes,
            FileName = input.FileName,
            ChatId = input.ChatId.ToString(),
            MemoryName = input.MemoryName,
        };
    }
}

#pragma warning restore SKEXP0080
