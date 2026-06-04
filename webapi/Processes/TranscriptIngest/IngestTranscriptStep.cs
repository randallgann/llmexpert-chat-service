// Copyright (c) Microsoft. All rights reserved.

#pragma warning disable SKEXP0080 // KernelProcessStep is for evaluation purposes only

using Microsoft.Extensions.DependencyInjection;
using Microsoft.KernelMemory;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Processes.TranscriptIngest;

/// <summary>
/// Step 2 of the TranscriptIngest process.
/// Calls <see cref="IKernelMemory.ImportDocumentAsync"/> exactly once per process invocation
/// (one invocation per transcript segment, per ADR-001).
/// Per ADR-001, chunk + embed + store collapse to this single KernelMemory call — no custom
/// chunking or embedding is performed outside KernelMemory.
/// Two types (IngestDocumentStep and IngestTranscriptStep) are preserved to maintain
/// clear event-routing semantics in their respective process graphs.
/// </summary>
internal sealed class IngestTranscriptStep : KernelProcessStep
{
    /// <summary>
    /// Ingests the prepared transcript segment into KernelMemory.
    /// Reconstructs the <see cref="DocumentUploadRequest"/> from the serializable
    /// <see cref="PreparedTranscriptData"/> payload (MemoryStream is created here from bytes,
    /// not transported across the step boundary — Pitfall #4 mitigation).
    /// Applies the pre-formatted tag dictionary assembled by PrepareTranscriptStep.
    /// Calls ImportDocumentAsync exactly once — ADR-001 invariant.
    /// </summary>
    /// <param name="context">Step execution context (provided by LocalRuntime).</param>
    /// <param name="kernel">Per-user Kernel; services provide IKernelMemory.</param>
    /// <param name="preparedData">Serializable intermediate payload from PrepareTranscriptStep.</param>
    /// <returns>KernelMemory document ID returned by ImportDocumentAsync.</returns>
    [KernelFunction]
    public async ValueTask<string> IngestAsync(
        KernelProcessStepContext context,
        Kernel kernel,
        PreparedTranscriptData preparedData)
    {
        var memoryClient = kernel.Services.GetRequiredService<IKernelMemory>();

        // Reconstruct MemoryStream here (not transported across step boundary per Pitfall #4).
        using var stream = new MemoryStream(preparedData.ContentBytes);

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

        // Apply pre-formatted tag dictionary from PrepareTranscriptStep.
        foreach (var tag in preparedData.Tags)
        {
            uploadRequest.Tags.Add(tag.Key, tag.Value);
        }

        // Single ImportDocumentAsync call — ADR-001 invariant (chunk+embed+store collapse to one KM call).
        return await memoryClient.ImportDocumentAsync(uploadRequest, context: null, cancellationToken: default);
    }
}

#pragma warning restore SKEXP0080
