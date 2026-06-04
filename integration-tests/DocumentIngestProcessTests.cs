// Copyright (c) Microsoft. All rights reserved.

// Phase 5 — PRC-01 and PRC-03 tests for the DocumentIngest KernelProcess.
//
// PRC-01: DocumentIngestProcess runs Prepare→Ingest steps, calls
//         IKernelMemory.ImportDocumentAsync exactly once per document,
//         and routes to the "memory" collection type (dual-collection architecture).
//
// PRC-03: LocalKernelProcessFactory.StartAsync(kernel, event) completes under
//         LocalRuntime within test timeout.
//
// API note (Pitfall #5 — resolved): Process.Core 1.72.0-alpha ships
// LocalKernelProcessFactory.StartAsync(KernelProcess, Kernel, KernelProcessEvent)
// as a static method, NOT as a kp.StartAsync extension method as documented in older
// research. The static factory API is used throughout.
//
// NSubstitute pattern from SignalRStreamingTests.cs:109.

#pragma warning disable SKEXP0080 // LocalKernelProcessFactory and related types are experimental

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CopilotChat.WebApi.Processes.DocumentIngest;
using CopilotChat.WebApi.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.KernelMemory;
using Microsoft.KernelMemory.Context;
using Microsoft.SemanticKernel;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// PRC-01 + PRC-03: DocumentIngestProcess happy-path tests.
/// All tests are [Trait("Category","Phase5")].
/// </summary>
public class DocumentIngestProcessTests
{
    // ---------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Builds a minimal Kernel with mocked IKernelMemory and QdrantCollectionManager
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
            .Returns(callInfo => Task.FromResult("test-doc-id"));

        // Use the interface (IQdrantCollectionManager) — fully mockable with NSubstitute.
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

    private static DocumentPrepareInput BuildTestInput(string userId = "user1", string contextId = "ctx1")
    {
        return new DocumentPrepareInput
        {
            FileBytes = new byte[] { 1, 2, 3, 4, 5 },
            FileName = "test.txt",
            UserId = userId,
            ContextId = contextId,
            ChatId = Guid.NewGuid(),
            MemoryName = "chat-memory",
            DocumentId = Guid.NewGuid().ToString(),
        };
    }

    // ---------------------------------------------------------------------------
    // PRC-01 Test 1: Process calls ImportDocumentAsync exactly once per document
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task DocumentIngestProcess_RunsPrepareThenIngest_CallsImportDocumentAsyncOnce()
    {
        // Arrange
        const string expectedCollection = "cc_user1_ctx1_memory";
        var (kernel, mockKernelMemory, _) = BuildTestKernel(expectedCollection);
        var input = BuildTestInput();
        var kp = DocumentIngestProcess.Build();

        // Act — PRC-03: StartAsync completes via LocalRuntime (no distributed runtime).
        await using var running = await LocalKernelProcessFactory.StartAsync(
            kp,
            kernel,
            new KernelProcessEvent { Id = "Start", Data = input });

        // Assert — PRC-01: single ImportDocumentAsync call (ADR-001 invariant).
        await mockKernelMemory
            .Received(1)
            .ImportDocumentAsync(
                Arg.Any<DocumentUploadRequest>(),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------------------
    // PRC-01 Test 2: Process routes to "memory" collection type (not "default")
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task DocumentIngestProcess_RoutesToMemoryCollection_NotDefault()
    {
        // Arrange — collection name ends with "_memory" (dual-collection arch: documents → -memory).
        const string expectedCollection = "cc_user1_ctx1_memory";
        var (kernel, mockKernelMemory, mockQdrant) = BuildTestKernel(expectedCollection);
        var input = BuildTestInput();
        var kp = DocumentIngestProcess.Build();

        // Act
        await using var running = await LocalKernelProcessFactory.StartAsync(
            kp,
            kernel,
            new KernelProcessEvent { Id = "Start", Data = input });

        // Assert — Index contains "_memory" suffix, NOT "_default".
        await mockKernelMemory
            .Received(1)
            .ImportDocumentAsync(
                Arg.Is<DocumentUploadRequest>(r =>
                    r.Index == expectedCollection &&
                    r.Index.EndsWith("_memory", StringComparison.Ordinal)),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>());

        // EnsureCollectionExistsAsync was called with "memory" type.
        await mockQdrant
            .Received(1)
            .EnsureCollectionExistsAsync(
                Arg.Is<string>(s => s == input.UserId),
                Arg.Is<string>(s => s == input.ContextId),
                Arg.Is<string>(s => s == "memory"));
    }

    // ---------------------------------------------------------------------------
    // PRC-01 Test 3: Process does not call chunk APIs outside KernelMemory (ADR-001)
    // ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Phase5")]
    public async Task DocumentIngestProcess_DoesNotChunkOutsideKernelMemory()
    {
        // Arrange
        const string expectedCollection = "cc_user1_ctx1_memory";
        var (kernel, mockKernelMemory, _) = BuildTestKernel(expectedCollection);
        var input = BuildTestInput();
        var kp = DocumentIngestProcess.Build();

        // Act
        await using var running = await LocalKernelProcessFactory.StartAsync(
            kp,
            kernel,
            new KernelProcessEvent { Id = "Start", Data = input });

        // Assert — ADR-001: all chunking/embedding/storage flows through ImportDocumentAsync.
        // The Steps list must contain the standard KernelMemory pipeline steps.
        await mockKernelMemory
            .Received(1)
            .ImportDocumentAsync(
                Arg.Is<DocumentUploadRequest>(r =>
                    r.Steps.Contains("extract") &&
                    r.Steps.Contains("partition") &&
                    r.Steps.Contains("gen_embeddings") &&
                    r.Steps.Contains("save_records")),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>());

        // Only ImportDocumentAsync was called — no ImportTextAsync (custom text chunking).
        await mockKernelMemory
            .DidNotReceive()
            .ImportTextAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<TagCollection?>(),
                Arg.Any<string?>(),
                Arg.Any<IEnumerable<string>?>(),
                Arg.Any<IContext?>(),
                Arg.Any<CancellationToken>());
    }
}

#pragma warning restore SKEXP0080
