// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — Wave 0 test scaffolds for PRC-01 and PRC-03
//
// PRC-01: DocumentIngestProcess runs Prepare→Ingest steps, calls
//         IKernelMemory.ImportDocumentAsync exactly once per document,
//         and routes to the "memory" collection type (dual-collection architecture).
//
// PRC-03: kernelProcess.StartAsync(kernel, event) completes under LocalRuntime
//         within 30s timeout.
//
// These tests are RED by design — DocumentIngestProcess, PrepareDocumentStep,
// and IngestDocumentStep do not exist until Plan 06 creates them.
// Use Substitute.For<IKernelMemory>() (pattern: SignalRStreamingTests.cs:109).

using System.Threading.Tasks;
using Microsoft.KernelMemory;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// PRC-01 + PRC-03: DocumentIngestProcess happy-path tests.
/// All tests are [Trait("Category","Phase5")] and RED until Plan 06 creates the process types.
/// </summary>
public class DocumentIngestProcessTests
{
    // ---------------------------------------------------------------------------
    // PRC-01 Test 1: Process calls ImportDocumentAsync exactly once per document
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task DocumentIngestProcess_RunsPrepareThenIngest_CallsImportDocumentAsyncOnce()
    {
        // Arrange — mock IKernelMemory (pattern: SignalRStreamingTests.cs:109)
        var mockKernelMemory = Substitute.For<IKernelMemory>();

        // Guard — DocumentIngestProcess, PrepareDocumentStep, IngestDocumentStep
        // do not exist until Plan 06.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 06: build DocumentIngestProcess, start via kp.StartAsync(kernel, event), assert mockKernelMemory.Received(1).ImportDocumentAsync(Arg.Any<DocumentUploadRequest>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()). ADR-001: single ImportDocumentAsync call, no chunk/embed/store split.");

        await Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------
    // PRC-01 Test 2: Process routes to "memory" collection type (not "default")
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task DocumentIngestProcess_RoutesToMemoryCollection_NotDefault()
    {
        // Guard — PrepareDocumentStep.EnsureCollectionExistsAsync uses "memory" type.
        // CLAUDE.md dual-collection rule: documents go to -memory, transcripts go to -default.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 06: assert that the DocumentUploadRequest.Index passed to ImportDocumentAsync contains the \"memory\" collection suffix (cc_{userId}_{contextId}_memory), NOT the \"default\" suffix. Verifies dual-collection routing from PrepareDocumentStep.");

        await Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------
    // PRC-01 Test 3: Process does not call chunk APIs outside KernelMemory (ADR-001)
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task DocumentIngestProcess_DoesNotChunkOutsideKernelMemory()
    {
        // Guard — ADR-001 invariant: chunk + embed + store collapse to a single
        // IKernelMemory.ImportDocumentAsync call. The process must NOT invoke any
        // custom chunking, embedding, or store APIs directly.
        Assert.Fail("Wave 0 scaffold — implemented by Plan 06: assert no calls to custom chunking APIs outside IKernelMemory (ADR-001 invariant). All chunk/embed/store must flow through ImportDocumentAsync exclusively.");

        await Task.CompletedTask;
    }
}
