// Copyright (c) Microsoft. All rights reserved.

#pragma warning disable SKEXP0080 // KernelProcessStep is for evaluation purposes only

using Microsoft.Extensions.DependencyInjection;
using Microsoft.KernelMemory;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Processes.DocumentIngest;

/// <summary>
/// Step 2 of the DocumentIngest process.
/// Calls <see cref="IKernelMemory.ImportDocumentAsync"/> exactly once per process invocation.
/// Per ADR-001, chunk + embed + store collapse to this single KernelMemory call — no custom
/// chunking or embedding is performed outside KernelMemory.
/// </summary>
public sealed class IngestDocumentStep : KernelProcessStep
{
    /// <summary>
    /// Ingests the prepared document into KernelMemory.
    /// Reconstructs the <see cref="DocumentUploadRequest"/> from the serializable
    /// <see cref="PreparedDocumentData"/> payload (MemoryStream is created here from bytes,
    /// not transported across the step boundary — Pitfall #4 mitigation).
    /// </summary>
    /// <param name="context">Step execution context (provided by LocalRuntime).</param>
    /// <param name="kernel">Per-user Kernel; services provide IKernelMemory.</param>
    /// <param name="preparedData">Intermediate payload from PrepareDocumentStep.</param>
    /// <returns>KernelMemory document ID returned by ImportDocumentAsync.</returns>
    [KernelFunction]
    public async ValueTask<string> IngestAsync(
        KernelProcessStepContext context,
        Kernel kernel,
        PreparedDocumentData preparedData)
    {
        var memoryClient = kernel.Services.GetRequiredService<IKernelMemory>();

        // Reconstruct MemoryStream here (not transported across step boundary per Pitfall #4).
        using var stream = new MemoryStream(preparedData.FileBytes);

        var uploadRequest = new DocumentUploadRequest
        {
            DocumentId = preparedData.DocumentId,
            Index = preparedData.Index,
            Files = new List<DocumentUploadRequest.UploadedFile>
            {
                new(preparedData.FileName, stream),
            },
            Steps = new List<string> { "extract", "partition", "gen_embeddings", "save_records" },
        };

        // Tags copied verbatim from KernelMemoryClientExtensions.StoreDocumentAsync:
        uploadRequest.Tags.Add("chatid", preparedData.ChatId);
        uploadRequest.Tags.Add("memory", preparedData.MemoryName);

        // Single ImportDocumentAsync call — ADR-001 invariant (chunk+embed+store collapse to one KM call).
        return await memoryClient.ImportDocumentAsync(uploadRequest, context: null, cancellationToken: default);
    }
}

#pragma warning restore SKEXP0080
