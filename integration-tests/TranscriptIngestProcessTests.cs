// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Wave 0 test scaffolds for PRC-02 and PRC-03
//
// PRC-02: TranscriptIngestProcess runs one process invocation per segment,
//         calls IKernelMemory.ImportDocumentAsync once per segment, routes to
//         the "default" collection type, and preserves segment metadata tags.
//
// PRC-03: kernelProcess.StartAsync(kernel, event) completes under LocalRuntime
//         within 30s timeout.
//
// These tests are RED — TranscriptIngestProcess, PrepareTranscriptStep, and
// IngestTranscriptStep do not exist until Plan 07 creates them.

using System.Threading.Tasks;
using Microsoft.KernelMemory;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// PRC-02 + PRC-03: TranscriptIngestProcess happy-path tests.
/// All tests are [Trait("Category","Phase5")] and RED until Plan 07 creates the process types.
/// </summary>
public class TranscriptIngestProcessTests
{
    // ---------------------------------------------------------------------------
    // PRC-02 Test 1: Process calls ImportDocumentAsync once per segment (3 segments = 3 calls)
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task TranscriptIngestProcess_RunsPerSegment_CallsImportDocumentAsyncPerSegment()
    {
        // Arrange — mock IKernelMemory (pattern: SignalRStreamingTests.cs:109)
        var mockKernelMemory = Substitute.For<IKernelMemory>();

        // Guard — TranscriptIngestProcess, PrepareTranscriptStep, IngestTranscriptStep
        // do not exist until Plan 07.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 07: for 3 transcript segments, start 3 process invocations, assert mockKernelMemory.Received(3).ImportDocumentAsync(Arg.Any<DocumentUploadRequest>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()). Per-segment isolation matches TranscriptImportController.cs:166-173 exception-handling behavior.");

        await Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------
    // PRC-02 Test 2: Process routes to "default" collection type (not "memory")
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task TranscriptIngestProcess_RoutesToDefaultCollection()
    {
        // Guard — PrepareTranscriptStep must use "default" collection type.
        // CLAUDE.md dual-collection rule: transcripts go to -default, documents go to -memory.
        // Source: TranscriptImportController.cs:93,96 — type="default".
        Assert.Fail("Wave 0 scaffold — implemented by Plan 07: assert that the DocumentUploadRequest.Index passed to ImportDocumentAsync contains the \"default\" collection suffix (cc_{userId}_{contextId}_default), NOT \"memory\". Verifies dual-collection routing from PrepareTranscriptStep.");

        await Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------
    // PRC-02 Test 3: Process preserves segment metadata tags
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task TranscriptIngestProcess_PreservesSegmentTags()
    {
        // Guard — PrepareTranscriptStep must preserve segment metadata tags per
        // TranscriptImportController.cs:134-155:
        //   uploadRequest.Tags: start_time, end_time, video_id, video_title,
        //   video_url, user_id, channel_id, content_type="video_transcript", import_id.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 07: assert that the DocumentUploadRequest passed to ImportDocumentAsync has Tags containing start_time, end_time, and video_id per TranscriptImportController.cs:134-155. Verifies segment metadata preservation through the process step.");

        await Task.CompletedTask;
    }
}
