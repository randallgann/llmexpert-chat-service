// Copyright (c) Microsoft. All rights reserved.

#pragma warning disable SKEXP0080 // LocalKernelProcessFactory is for evaluation purposes only

using System.IO;
using System.Text;
using CopilotChat.WebApi.Auth;
using CopilotChat.WebApi.Extensions;
using CopilotChat.WebApi.Models.Request;
using CopilotChat.WebApi.Models.Response;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Processes.TranscriptIngest;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Storage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.KernelMemory;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Process;

namespace CopilotChat.WebApi.Controllers;

/// <summary>
/// Controller for importing content data into memory.
/// Supports both the new generic import-content endpoint and the legacy import-transcript endpoint.
/// </summary>
[ApiController]
[Route("api/memory")]
public class TranscriptImportController : ControllerBase
{
    private readonly ILogger<TranscriptImportController> _logger;
    private readonly IAuthInfo _authInfo;
    private readonly Services.QdrantCollectionManager _qdrantCollectionManager;
    private readonly ChatSessionRepository _chatSessionRepository;
    private readonly IKernelManager _kernelManager;
    private readonly IKernelMemory _memoryClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="TranscriptImportController"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="authInfo">The authentication info.</param>
    /// <param name="qdrantCollectionManager">The Qdrant collection manager.</param>
    /// <param name="chatSessionRepository">The chat session repository.</param>
    /// <param name="kernelManager">The kernel manager for per-user kernel access.</param>
    /// <param name="memoryClient">The shared kernel-memory engine (app-root singleton).</param>
    public TranscriptImportController(
        ILogger<TranscriptImportController> logger,
        IAuthInfo authInfo,
        Services.QdrantCollectionManager qdrantCollectionManager,
        ChatSessionRepository chatSessionRepository,
        IKernelManager kernelManager,
        IKernelMemory memoryClient)
    {
        this._logger = logger;
        this._authInfo = authInfo;
        this._qdrantCollectionManager = qdrantCollectionManager;
        this._chatSessionRepository = chatSessionRepository;
        this._kernelManager = kernelManager;
        this._memoryClient = memoryClient;
    }

    /// <summary>
    /// Imports transcript data into memory for the specified user and channel.
    /// Each segment is processed by a <see cref="TranscriptIngestProcess"/> invocation
    /// (PrepareTranscriptStep → IngestTranscriptStep) preserving per-segment exception isolation.
    /// </summary>
    /// <param name="request">The import request containing transcript data.</param>
    /// <returns>Import status and collection information.</returns>
    [HttpPost]
    [Route("import-transcript")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [Authorize]
    public async Task<IActionResult> ImportTranscriptAsync(
        [FromBody] ImportTranscriptRequest request)
    {
        try
        {
            // Validate request
            if (string.IsNullOrEmpty(request.UserId) || string.IsNullOrEmpty(request.ChannelId))
            {
                return this.BadRequest("UserId and ChannelId are required.");
            }

            if (string.IsNullOrEmpty(request.VideoId) || request.Segments == null || !request.Segments.Any())
            {
                return this.BadRequest("VideoId and Segments are required.");
            }

            // Sanitize input for logging
            var sanitizedUserId = GetSanitizedParameter(request.UserId);
            var sanitizedChannelId = GetSanitizedParameter(request.ChannelId);
            var sanitizedVideoId = GetSanitizedParameter(request.VideoId);

            this._logger.LogInformation(
                "Starting transcript import for user {UserId}, channel {ChannelId}, video {VideoId} with {SegmentCount} segments",
                sanitizedUserId, sanitizedChannelId, sanitizedVideoId, request.Segments.Count);

            // Note: Channel validation is handled by the calling service (API service)
            // We trust that the API service has already validated user permissions

            // Get collection name for response (PrepareTranscriptStep will also ensure it exists).
            await this._qdrantCollectionManager.EnsureCollectionExistsAsync(request.UserId, request.ChannelId, "default");
            string collectionName = this._qdrantCollectionManager.GetCollectionNameString(request.UserId, request.ChannelId, "default");

            // Generate unique import ID (shared across all segments in this import batch).
            string importId = Guid.NewGuid().ToString();

            // Resolve per-user kernel ONCE outside the loop (T-05-07-03: one kernel per request, no cross-user leak).
            // contextId for transcripts is channelId per dual-collection arch (CLAUDE.md).
            Kernel kernel = await this._kernelManager.GetUserKernelAsync(request.UserId, request.ChannelId);

            // Build the process ONCE; start it once per segment (segment iteration at controller level per PATTERNS.md:232).
            var kp = TranscriptIngestProcess.Build();

            // Import each transcript segment
            int successfulImports = 0;
            for (int i = 0; i < request.Segments.Count; i++)
            {
                var segment = request.Segments[i];

                // Skip empty segments
                if (string.IsNullOrWhiteSpace(segment.Text))
                {
                    continue;
                }

                try
                {
                    // Create document ID with video and segment info (mirrors legacy pattern at line 116).
                    string documentId = $"video_{request.VideoId}_{i:000}";

                    // Build the POCO event payload (primitive-only per Pitfall #4).
                    var prepareInput = new TranscriptPrepareInput
                    {
                        UserId = request.UserId,
                        ChannelId = request.ChannelId,
                        VideoId = request.VideoId,
                        VideoTitle = request.VideoTitle,
                        VideoUrl = request.VideoUrl,
                        StartTime = segment.StartTime,
                        EndTime = segment.EndTime,
                        Text = segment.Text,
                        SegmentIndex = i,
                        ImportId = importId,
                        DocumentId = documentId,
                    };

                    // One process invocation per segment — preserves per-segment exception-isolation boundary.
                    await using var running = await LocalKernelProcessFactory.StartAsync(
                        kp,
                        kernel,
                        new KernelProcessEvent { Id = "Start", Data = prepareInput });

                    successfulImports++;

                    this._logger.LogDebug(
                        "Imported segment {SegmentIndex} for video {VideoId} into collection {CollectionName}",
                        i, sanitizedVideoId, collectionName);
                }
                catch (Exception segmentException)
                {
                    this._logger.LogError(segmentException,
                        "Failed to import segment {SegmentIndex} for video {VideoId}: {Error}",
                        i, sanitizedVideoId, segmentException.Message);

                    // Continue with other segments instead of failing the entire import
                }
            }

            this._logger.LogInformation(
                "Completed transcript import for video {VideoId}. Successfully imported {SuccessCount} of {TotalCount} segments",
                sanitizedVideoId, successfulImports, request.Segments.Count);

            // Return success response
            return this.Ok(new ImportTranscriptResponse(
                importId: importId,
                status: successfulImports > 0 ? "success" : "failed",
                collectionName: collectionName,
                segmentsImported: successfulImports,
                error: successfulImports == 0 ? "No segments were successfully imported" : null
            ));
        }
        catch (Exception ex) when (!ex.IsCriticalException())
        {
            this._logger.LogError(ex, "Error importing transcript for video {VideoId}: {Error}",
                GetSanitizedParameter(request.VideoId), ex.Message);

            return this.StatusCode(StatusCodes.Status500InternalServerError,
                new ImportTranscriptResponse(
                    importId: string.Empty,
                    status: "error",
                    collectionName: string.Empty,
                    segmentsImported: 0,
                    error: "An error occurred while importing the transcript"
                ));
        }
    }

    /// <summary>
    /// Imports content data into memory for the specified user and context.
    /// Uses generic content-type-agnostic field names and stores the actual source type in tags.
    /// Each segment is processed by a <see cref="TranscriptIngestProcess"/> invocation
    /// (PrepareTranscriptStep → IngestTranscriptStep) via the content ingest path,
    /// preserving per-segment exception isolation.
    /// </summary>
    /// <param name="request">The import request containing content data.</param>
    /// <returns>Import status and collection information.</returns>
    [HttpPost]
    [Route("import-content")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [Authorize]
    public async Task<IActionResult> ImportContentAsync(
        [FromBody] ImportContentRequest request)
    {
        try
        {
            // Validate request
            if (string.IsNullOrEmpty(request.UserId) || string.IsNullOrEmpty(request.ChannelId))
            {
                return this.BadRequest("UserId and ChannelId are required.");
            }

            if (string.IsNullOrEmpty(request.ContentId) || request.Segments == null || !request.Segments.Any())
            {
                return this.BadRequest("ContentId and Segments are required.");
            }

            // Sanitize input for logging
            var sanitizedUserId = GetSanitizedParameter(request.UserId);
            var sanitizedChannelId = GetSanitizedParameter(request.ChannelId);
            var sanitizedContentId = GetSanitizedParameter(request.ContentId);

            this._logger.LogInformation(
                "Starting content import for user {UserId}, channel {ChannelId}, content {ContentId} ({SourceType}) with {SegmentCount} segments",
                sanitizedUserId, sanitizedChannelId, sanitizedContentId, request.SourceType, request.Segments.Count);

            // Ensure the collection exists
            await this._qdrantCollectionManager.EnsureCollectionExistsAsync(request.UserId, request.ChannelId, "default");

            // Get collection name
            string collectionName = this._qdrantCollectionManager.GetCollectionNameString(request.UserId, request.ChannelId, "default");

            // Generate unique import ID
            string importId = Guid.NewGuid().ToString();

            // Use the app-root singleton IKernelMemory (registered by AddKernelMemoryServices). Per-tenant
            // isolation is enforced downstream by the Qdrant collection name (Index below), not by a per-user
            // memory engine — every other memory consumer injects this same singleton via [FromServices].
            // (The prior kernel.Services.GetRequiredService<IKernelMemory>() threw: the per-user kernel, built
            // from a fresh Kernel.CreateBuilder(), never registers IKernelMemory.)

            // Import each content segment
            int successfulImports = 0;
            for (int i = 0; i < request.Segments.Count; i++)
            {
                var segment = request.Segments[i];

                // Skip empty segments
                if (string.IsNullOrWhiteSpace(segment.Text))
                {
                    continue;
                }

                try
                {
                    // Create document ID with content and segment info
                    string documentId = $"content_{request.ContentId}_{i:000}";

                    // Create formatted content with metadata
                    string formattedContent = $"""
                        Content: {request.ContentTitle}
                        URL: {request.ContentUrl}
                        Type: {request.SourceType}
                        Segment: {segment.StartTime:F1} - {segment.EndTime:F1}

                        {segment.Text}
                        """;

                    // Create stream from text content as UTF-8 without a BOM: Encoding.UTF8 writes one, and it
                    // ended up at the start of every header-bearing partition (issue #13).
                    using var stream = new MemoryStream();
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
                    await writer.WriteAsync(formattedContent);
                    await writer.FlushAsync();
                    stream.Position = 0;

                    // Create upload request with metadata
                    var uploadRequest = new DocumentUploadRequest
                    {
                        DocumentId = documentId,
                        Index = collectionName,
                        Files = new List<DocumentUploadRequest.UploadedFile>
                        {
                            new($"content_{request.ContentId}_{i:000}.txt", stream)
                        },
                        Steps = new List<string> { "extract", "partition", "gen_embeddings", "save_records" }
                    };

                    // Add tags with content-type-agnostic names
                    uploadRequest.Tags.Add("user_id", request.UserId);
                    uploadRequest.Tags.Add("channel_id", request.ChannelId);
                    uploadRequest.Tags.Add("content_id", request.ContentId);
                    uploadRequest.Tags.Add("content_title", request.ContentTitle);
                    uploadRequest.Tags.Add("content_url", request.ContentUrl);
                    uploadRequest.Tags.Add("start_time", segment.StartTime.ToString("F1"));
                    uploadRequest.Tags.Add("end_time", segment.EndTime.ToString("F1"));
                    uploadRequest.Tags.Add("content_type", request.SourceType);
                    uploadRequest.Tags.Add("import_id", importId);

                    // META-02: channel_name and upload_date enrichment tags (guarded — only written when non-empty)
                    if (!string.IsNullOrEmpty(request.ChannelName))
                    {
                        uploadRequest.Tags.Add("channel_name", request.ChannelName);
                    }

                    if (!string.IsNullOrEmpty(request.UploadDate))
                    {
                        uploadRequest.Tags.Add("upload_date", request.UploadDate);
                    }

                    // timestamp_position: per-segment alias of start_time for Phase 21 source citation clarity
                    uploadRequest.Tags.Add("timestamp_position", segment.StartTime.ToString("F1"));

                    // Import via the shared IKernelMemory singleton; the Index above scopes it to this tenant's collection.
                    await this._memoryClient.ImportDocumentAsync(uploadRequest);

                    successfulImports++;

                    this._logger.LogDebug(
                        "Imported segment {SegmentIndex} for content {ContentId} into collection {CollectionName}",
                        i, sanitizedContentId, collectionName);
                }
                catch (Exception segmentException)
                {
                    this._logger.LogError(segmentException,
                        "Failed to import segment {SegmentIndex} for content {ContentId}: {Error}",
                        i, sanitizedContentId, segmentException.Message);

                    // Continue with other segments instead of failing the entire import
                }
            }

            this._logger.LogInformation(
                "Completed content import for {ContentId}. Successfully imported {SuccessCount} of {TotalCount} segments",
                sanitizedContentId, successfulImports, request.Segments.Count);

            // Return success response
            return this.Ok(new ImportContentResponse(
                importId: importId,
                status: successfulImports > 0 ? "success" : "failed",
                collectionName: collectionName,
                segmentsImported: successfulImports,
                error: successfulImports == 0 ? "No segments were successfully imported" : null
            ));
        }
        catch (Exception ex) when (!ex.IsCriticalException())
        {
            this._logger.LogError(ex, "Error importing content {ContentId}: {Error}",
                GetSanitizedParameter(request.ContentId), ex.Message);

            return this.StatusCode(StatusCodes.Status500InternalServerError,
                new ImportContentResponse(
                    importId: string.Empty,
                    status: "error",
                    collectionName: string.Empty,
                    segmentsImported: 0,
                    error: "An error occurred while importing the content"
                ));
        }
    }

    #region Private

    private static string GetSanitizedParameter(string parameterValue)
    {
        return parameterValue.Replace(Environment.NewLine, string.Empty, StringComparison.Ordinal);
    }

    #endregion
}

#pragma warning restore SKEXP0080
