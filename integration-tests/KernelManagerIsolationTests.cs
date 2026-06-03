// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Models.Kernel;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// INT-05: Verifies that KernelManager enforces composite-key isolation:
/// distinct (userId, contextId) pairs yield distinct Kernel instances,
/// and the same pair returns the cached instance.
/// Also verifies per-user Qdrant collection scoping.
/// </summary>
public class KernelManagerIsolationTests
{
    private record ManagerBundle(
        KernelManager Manager,
        ISemanticKernelProvider Provider,
        IQdrantCollectionManager QdrantMgr,
        IUserKernelConfigRepository ConfigRepo,
        IUserApiKeyRetrievalService ApiKeyService,
        IServiceProvider ServiceProvider);

    private static ManagerBundle ConstructManager()
    {
        // ISemanticKernelProvider: each call returns a freshly built Kernel (distinct instance)
        var mockProvider = Substitute.For<ISemanticKernelProvider>();
        mockProvider
            .GetCompletionKernel(Arg.Any<UserKernelConfig>())
            .Returns(_ => Kernel.CreateBuilder().Build());

        // IUserKernelConfigRepository: return null so KernelManager uses default config creation
        var mockConfigRepo = Substitute.For<IUserKernelConfigRepository>();
        mockConfigRepo
            .GetConfigAsync(Arg.Any<string>(), Arg.Any<string?>())
            .Returns((UserKernelConfig?)null);
        mockConfigRepo
            .SaveConfigAsync(Arg.Any<UserKernelConfig>())
            .Returns(Task.CompletedTask);

        // IQdrantCollectionManager: allow collection ensure to succeed
        var mockQdrantMgr = Substitute.For<IQdrantCollectionManager>();
        mockQdrantMgr
            .EnsureCollectionExistsAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string>())
            .Returns(Task.FromResult(true));
        mockQdrantMgr
            .GetCollectionNameString(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(callInfo => $"cc_{callInfo.ArgAt<string>(0)}_{callInfo.ArgAt<string>(1)}-{callInfo.ArgAt<string>(2)}");
        mockQdrantMgr
            .ListCollectionsAsync()
            .Returns(Task.FromResult<IEnumerable<string>>(Enumerable.Empty<string>()));

        // IUserApiKeyRetrievalService: no API keys needed
        var mockApiKeyService = Substitute.For<IUserApiKeyRetrievalService>();
        mockApiKeyService
            .GetUserApiKeyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((string?)null);

        // IServiceProvider: used by SemanticKernelExtensions.RegisterChatPlugin — return null
        // so that GetRequiredService throws, but KernelManager catches and continues
        var mockServiceProvider = Substitute.For<IServiceProvider>();
        mockServiceProvider
            .GetService(Arg.Any<Type>())
            .Returns((object?)null);

        var manager = new KernelManager(
            NullLogger<KernelManager>.Instance,
            mockServiceProvider,
            mockConfigRepo,
            mockProvider,
            mockQdrantMgr,
            mockApiKeyService);

        return new ManagerBundle(manager, mockProvider, mockQdrantMgr, mockConfigRepo, mockApiKeyService, mockServiceProvider);
    }

    /// <summary>
    /// Test 1 (distinct user/distinct context): GetUserKernelAsync for two different
    /// (userId, contextId) pairs returns distinct Kernel instances.
    /// </summary>
    [Fact]
    public async Task GetUserKernelAsync_ReturnDistinctKernels_ForDifferentUsers()
    {
        var bundle = ConstructManager();

        var kernel1 = await bundle.Manager.GetUserKernelAsync("user-alice", "ctx-1");
        var kernel2 = await bundle.Manager.GetUserKernelAsync("user-bob", "ctx-2");

        Assert.NotSame(kernel1, kernel2);
    }

    /// <summary>
    /// Test 2 (cache by composite key): Two consecutive calls for the same (userId, contextId)
    /// pair return the same Kernel instance (cache contract).
    /// </summary>
    [Fact]
    public async Task GetUserKernelAsync_ReturnsSameKernel_ForSameCompositeKey()
    {
        var bundle = ConstructManager();

        var kernel1 = await bundle.Manager.GetUserKernelAsync("user-alice", "ctx-1");
        var kernel1Again = await bundle.Manager.GetUserKernelAsync("user-alice", "ctx-1");

        Assert.Same(kernel1, kernel1Again);
    }

    /// <summary>
    /// Test 3 (same user, different context): GetUserKernelAsync for the same userId but
    /// two different contextIds returns distinct Kernel instances (composite-key contract).
    /// </summary>
    [Fact]
    public async Task GetUserKernelAsync_ReturnDistinctKernels_ForSameUserDifferentContext()
    {
        var bundle = ConstructManager();

        var kernel1 = await bundle.Manager.GetUserKernelAsync("user-alice", "ctx-1");
        var kernel2 = await bundle.Manager.GetUserKernelAsync("user-alice", "ctx-2");

        Assert.NotSame(kernel1, kernel2);
    }

    /// <summary>
    /// Test 4 (collection name isolation): IQdrantCollectionManager.EnsureCollectionExistsAsync
    /// is invoked with each distinct userId — verifying the cc_{normalizedUserId}_...
    /// isolation contract from CLAUDE.md.
    /// </summary>
    [Fact]
    public async Task GetUserKernelAsync_EnsuresCollectionExistsForEachUser()
    {
        var bundle = ConstructManager();

        await bundle.Manager.GetUserKernelAsync("user-alice", "ctx-1");
        await bundle.Manager.GetUserKernelAsync("user-bob", "ctx-2");

        // Each user must have their collection ensured independently
        await bundle.QdrantMgr.Received().EnsureCollectionExistsAsync("user-alice", Arg.Any<string>(), Arg.Any<string>());
        await bundle.QdrantMgr.Received().EnsureCollectionExistsAsync("user-bob", Arg.Any<string>(), Arg.Any<string>());
    }
}
