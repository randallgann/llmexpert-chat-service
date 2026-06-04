// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — PRC-02 and PRC-03 tests for the TranscriptIngest KernelProcess.
//
// PRC-02: TranscriptIngestProcess runs one process invocation per segment,
//         calls IKernelMemory.ImportDocumentAsync once per segment, routes to
//         the "default" collection type, and preserves segment metadata tags.
//
// PRC-03: LocalKernelProcessFactory.StartAsync(KernelProcess, Kernel, KernelProcessEvent)
//         completes under LocalRuntime within test timeout.
//
// API note (Pitfall #5 — resolved): Process.Core 1.72.0-alpha ships
// LocalKernelProcessFactory.StartAsync(KernelProcess, Kernel, KernelProcessEvent)
// as a static method. The static factory API is used throughout.
//
// NSubstitute pattern from DocumentIngestProcessTests.cs.

#pragma warning disable SKEXP0080 // LocalKernelProcessFactory and related types are experimental

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CopilotChat.WebApi.Processes.TranscriptIngest;
using CopilotChat.WebApi.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.KernelMemory;
using Microsoft.KernelMemory.Context;
using Microsoft.SemanticKernel;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// PRC-02 + PRC-03: TranscriptIngestProcess happy-path tests.
/// All tests are [Trait("Category","Phase5")].
/// </summary>
public class TranscriptIngestProcessTests
{
    // ---------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Builds a minimal Kernel with mocked IKernelMemory and IQdrantCollectionManager
    /// registered in its service container.
    /// </summary>
    private static (Kernel kernel, IKernelMemory mockKernelMemory, IQdrantCollectionManager mockQdrant) BuildTestKernel(
        string expectedCollectionName)
    {
        var mockKernelMemory = Substitute.For<IKernelMemory>();
        mockKernelMemory
            .ImportDocumentAsync(
                Arg.Any<DocumentUploadRequest>(),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo => Task.FromResult("test-transcript-doc-id"));

        var mockQdrant = Substitute.For<IQdrantCollectionManager>();
        mockQdrant
            .EnsureCollectionExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(Task.FromResult(true));
        mockQdrant
            .GetCollectionNameString(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(expectedCollectionName);

        var kernelBuilder = Kernel.CreateBuilder();
        kernelBuilder.Services.AddSingleton(mockKernelMemory);
        kernelBuilder.Services.AddSingleton(mockQdrant);

        return (kernelBuilder.Build(), mockKernelMemory, mockQdrant);
    }

    private static TranscriptPrepareInput BuildTestInput(
        string userId = "user1",
        string channelId = "channel1",
        string videoId = "vid1",
        int segmentIndex = 0,
        double startTime = 0.0,
        double endTime = 5.0,
        string importId = "import-1")
    {
        return new TranscriptPrepareInput
        {
            UserId = userId,
            ChannelId = channelId,
            VideoId = videoId,
            VideoTitle = "Test Video",
            VideoUrl = "https://youtube.com/watch?v=vid1",
            StartTime = startTime,
            EndTime = endTime,
            Text = "This is a test transcript segment.",
            SegmentIndex = segmentIndex,
            ImportId = importId,
            DocumentId = $"video_{videoId}_{segmentIndex:000}",
        };
    }

    // ---------------------------------------------------------------------------
    // PRC-02 Test 1: Process calls ImportDocumentAsync once per segment (3 segments = 3 calls)
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task TranscriptIngestProcess_RunsPerSegment_CallsImportDocumentAsyncPerSegment()
    {
        // Arrange — mock IKernelMemory (pattern: DocumentIngestProcessTests.cs)
        const string expectedCollection = "cc_user1_channel1_default";
        var (kernel, mockKernelMemory, _) = BuildTestKernel(expectedCollection);
        var kp = TranscriptIngestProcess.Build();

        // Act — start 3 separate process invocations (one per segment, per PATTERNS.md:232).
        for (int i = 0; i < 3; i++)
        {
            var input = BuildTestInput(segmentIndex: i, startTime: i * 5.0, endTime: (i + 1) * 5.0);
            await using var running = await LocalKernelProcessFactory.StartAsync(
                kp,
                kernel,
                new KernelProcessEvent { Id = "Start", Data = input });
        }

        // Assert — PRC-02: 3 segments = 3 ImportDocumentAsync calls (one per process invocation).
        await mockKernelMemory
            .Received(3)
            .ImportDocumentAsync(
                Arg.Any<DocumentUploadRequest>(),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------------------
    // PRC-02 Test 2: Process routes to "default" collection type (not "memory")
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task TranscriptIngestProcess_RoutesToDefaultCollection()
    {
        // Arrange — collection name ends with "_default" (dual-collection arch: transcripts → -default).
        const string expectedCollection = "cc_user1_channel1_default";
        var (kernel, mockKernelMemory, mockQdrant) = BuildTestKernel(expectedCollection);
        var input = BuildTestInput();
        var kp = TranscriptIngestProcess.Build();

        // Act — PRC-03: StartAsync completes via LocalRuntime.
        await using var running = await LocalKernelProcessFactory.StartAsync(
            kp,
            kernel,
            new KernelProcessEvent { Id = "Start", Data = input });

        // Assert — Index contains "_default" suffix, NOT "_memory".
        // CLAUDE.md dual-collection rule: transcripts go to -default, documents go to -memory.
        await mockKernelMemory
            .Received(1)
            .ImportDocumentAsync(
                Arg.Is<DocumentUploadRequest>(r =>
                    r.Index == expectedCollection &&
                    r.Index.EndsWith("_default", StringComparison.Ordinal)),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>());

        // EnsureCollectionExistsAsync was called with "default" type (not "memory").
        await mockQdrant
            .Received(1)
            .EnsureCollectionExistsAsync(
                Arg.Is<string>(s => s == input.UserId),
                Arg.Is<string>(s => s == input.ChannelId),
                Arg.Is<string>(s => s == "default"));
    }

    // ---------------------------------------------------------------------------
    // PRC-02 Test 3: Process preserves segment metadata tags
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task TranscriptIngestProcess_PreservesSegmentTags()
    {
        // Arrange — verifies all nine tag keys from TranscriptImportController.cs:147-155.
        const string expectedCollection = "cc_user1_channel1_default";
        var (kernel, mockKernelMemory, _) = BuildTestKernel(expectedCollection);
        var input = BuildTestInput(
            userId: "user1",
            channelId: "channel1",
            videoId: "vid1",
            segmentIndex: 0,
            startTime: 10.5,
            endTime: 25.7,
            importId: "import-abc");
        var kp = TranscriptIngestProcess.Build();

        // Act
        await using var running = await LocalKernelProcessFactory.StartAsync(
            kp,
            kernel,
            new KernelProcessEvent { Id = "Start", Data = input });

        // Assert — all nine tag keys present per TranscriptImportController.cs:147-155.
        await mockKernelMemory
            .Received(1)
            .ImportDocumentAsync(
                Arg.Is<DocumentUploadRequest>(r =>
                    r.Tags.ContainsKey("start_time") &&
                    r.Tags["start_time"].Contains("10.5") &&
                    r.Tags.ContainsKey("end_time") &&
                    r.Tags["end_time"].Contains("25.7") &&
                    r.Tags.ContainsKey("video_id") &&
                    r.Tags["video_id"].Contains("vid1") &&
                    r.Tags.ContainsKey("user_id") &&
                    r.Tags["user_id"].Contains("user1") &&
                    r.Tags.ContainsKey("channel_id") &&
                    r.Tags["channel_id"].Contains("channel1") &&
                    r.Tags.ContainsKey("video_title") &&
                    r.Tags.ContainsKey("video_url") &&
                    r.Tags.ContainsKey("content_type") &&
                    r.Tags["content_type"].Contains("video_transcript") &&
                    r.Tags.ContainsKey("import_id") &&
                    r.Tags["import_id"].Contains("import-abc")),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>());
    }
}

#pragma warning restore SKEXP0080
