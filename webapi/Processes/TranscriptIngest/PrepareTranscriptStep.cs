// Copyright (c) Microsoft. All rights reserved.

#pragma warning disable SKEXP0080 // KernelProcessStep is for evaluation purposes only

using System.Text;
using CopilotChat.WebApi.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Processes.TranscriptIngest;

/// <summary>
/// Step 1 of the TranscriptIngest process.
/// Ensures the user-specific Qdrant "default" collection exists (dual-collection architecture:
/// transcripts route to the "default" type, not "memory"), then assembles a
/// <see cref="PreparedTranscriptData"/> POCO from the incoming <see cref="TranscriptPrepareInput"/>.
/// The stream is NOT constructed here — text bytes are forwarded as a byte[] to keep the
/// intermediate payload JSON-serializable across the LocalRuntime step boundary (Pitfall #4).
/// NOTE: transcript text is NOT logged (T-05-07-02 threat mitigation).
/// All nine legacy tag keys from TranscriptImportController are preserved verbatim.
/// </summary>
internal sealed class PrepareTranscriptStep : KernelProcessStep
{
    /// <summary>
    /// Prepares the transcript segment for ingestion.
    /// Resolves IQdrantCollectionManager from the per-user kernel's service container,
    /// ensures the "default" collection exists (dual-collection per CLAUDE.md), and returns
    /// a <see cref="PreparedTranscriptData"/> carrying the resolved collection name and content bytes.
    /// Tag keys are copied verbatim from TranscriptImportController.ImportTranscriptAsync:
    ///   user_id, channel_id, video_id, video_title, video_url,
    ///   start_time (F1), end_time (F1), content_type="video_transcript", import_id.
    /// </summary>
    /// <param name="context">Step execution context (provided by LocalRuntime).</param>
    /// <param name="kernel">Per-user Kernel; services provide IQdrantCollectionManager.</param>
    /// <param name="input">Event payload from the Start event.</param>
    /// <returns>Serializable intermediate data for IngestTranscriptStep.</returns>
    [KernelFunction]
    public async ValueTask<PreparedTranscriptData> PrepareAsync(
        KernelProcessStepContext context,
        Kernel kernel,
        TranscriptPrepareInput input)
    {
        var qdrantCollectionManager = kernel.Services.GetRequiredService<IQdrantCollectionManager>();

        // Dual-collection architecture: transcripts route to "default" type (not "memory").
        // Source: TranscriptImportController.cs:93,96 — EnsureCollectionExistsAsync(userId, channelId, "default").
        await qdrantCollectionManager.EnsureCollectionExistsAsync(input.UserId, input.ChannelId, "default");
        string collectionName = qdrantCollectionManager.GetCollectionNameString(input.UserId, input.ChannelId, "default");

        // File name template copied verbatim from TranscriptImportController.cs:141.
        string fileName = $"transcript_{input.VideoId}_{input.SegmentIndex:000}.txt";

        // Build formatted content (mirrors TranscriptImportController.cs:119-125).
        string formattedContent = $"""
            Video: {input.VideoTitle}
            URL: {input.VideoUrl}
            Time: {input.StartTime:F1}s - {input.EndTime:F1}s

            {input.Text}
            """;

        // Encode text as bytes here; IngestTranscriptStep wraps in MemoryStream (Pitfall #4 mitigation).
        byte[] contentBytes = Encoding.UTF8.GetBytes(formattedContent);

        // Tags copied verbatim from TranscriptImportController.cs:147-155.
        // Assembled here in PrepareTranscriptStep so the complete tag set travels with the POCO.
        var tags = new Dictionary<string, string>
        {
            { "user_id", input.UserId },
            { "channel_id", input.ChannelId },
            { "video_id", input.VideoId },
            { "video_title", input.VideoTitle },
            { "video_url", input.VideoUrl },
            { "start_time", input.StartTime.ToString("F1") },
            { "end_time", input.EndTime.ToString("F1") },
            { "content_type", "video_transcript" },
            { "import_id", input.ImportId },
        };

        return new PreparedTranscriptData
        {
            DocumentId = input.DocumentId,
            Index = collectionName,
            FileName = fileName,
            ContentBytes = contentBytes,
            Tags = tags,
        };
    }
}

#pragma warning restore SKEXP0080
