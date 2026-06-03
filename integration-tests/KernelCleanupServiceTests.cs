// Copyright (c) Microsoft. All rights reserved.

// INT-07: KernelCleanupService eviction assertion
//
// Tests verify that KernelCleanupService.ExecuteAsync correctly calls
// IKernelManager.ReleaseUserKernelAsync for each inactive composite key
// returned by IKernelManager.GetInactiveKernelKeys.
//
// The Plan 03-01 Wave 0 refactor removed the reflection-based _userKernels access
// and introduced IKernelManager.GetInactiveKernelKeys(TimeSpan) so that
// KernelCleanupService can be tested cleanly with a mocked IKernelManager.
//
// Key trick: CleanupIntervalMinutes = "0" collapses Task.Delay to near-zero,
// making the cleanup tick fire during the test window without FakeTimeProvider.
// See 03-PATTERNS.md line 277 for rationale.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CopilotChat.WebApi.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// INT-07: Verifies that KernelCleanupService evicts inactive kernels via
/// IKernelManager.GetInactiveKernelKeys + ReleaseUserKernelAsync.
/// </summary>
public class KernelCleanupServiceTests
{
    // ---------------------------------------------------------------------------
    // Helper: build IConfiguration with cleanup timings
    // ---------------------------------------------------------------------------

    private static IConfiguration BuildConfig(int cleanupIntervalMinutes = 0, int maxInactiveTimeMinutes = 60)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["KernelManagement:CleanupIntervalMinutes"] = cleanupIntervalMinutes.ToString(),
                ["KernelManagement:MaxInactiveTimeMinutes"] = maxInactiveTimeMinutes.ToString(),
            })
            .Build();
    }

    // ---------------------------------------------------------------------------
    // Helper: drive the BackgroundService lifecycle
    // ---------------------------------------------------------------------------

    private static async Task RunServiceAsync(KernelCleanupService service)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await service.StartAsync(cts.Token);
        await Task.Delay(150);
        await service.StopAsync(CancellationToken.None);
    }

    // ---------------------------------------------------------------------------
    // Test 1: Single inactive key — ReleaseUserKernelAsync called for that key
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task ExecuteAsync_ReleasesInactiveKernel_WhenSingleKeyReturned()
    {
        // Arrange
        var mockKernelManager = Substitute.For<IKernelManager>();
        mockKernelManager
            .GetInactiveKernelKeys(Arg.Any<TimeSpan>())
            .Returns(new[] { "alice:ctx-1" });

        var service = new KernelCleanupService(
            mockKernelManager,
            NullLogger<KernelCleanupService>.Instance,
            BuildConfig());

        // Act
        await RunServiceAsync(service);

        // Assert
        await mockKernelManager.Received().ReleaseUserKernelAsync("alice", "ctx-1");
    }

    // ---------------------------------------------------------------------------
    // Test 2: Multiple inactive keys — ReleaseUserKernelAsync called for each
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task ExecuteAsync_ReleasesAllInactiveKernels_WhenMultipleKeysReturned()
    {
        // Arrange
        var mockKernelManager = Substitute.For<IKernelManager>();
        mockKernelManager
            .GetInactiveKernelKeys(Arg.Any<TimeSpan>())
            .Returns(new[] { "alice:ctx-1", "bob:ctx-2" });

        var service = new KernelCleanupService(
            mockKernelManager,
            NullLogger<KernelCleanupService>.Instance,
            BuildConfig());

        // Act
        await RunServiceAsync(service);

        // Assert
        await mockKernelManager.Received().ReleaseUserKernelAsync("alice", "ctx-1");
        await mockKernelManager.Received().ReleaseUserKernelAsync("bob", "ctx-2");
    }

    // ---------------------------------------------------------------------------
    // Test 3: No inactive keys — ReleaseUserKernelAsync is never called
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task ExecuteAsync_DoesNotRelease_WhenNoInactiveKeysExist()
    {
        // Arrange
        var mockKernelManager = Substitute.For<IKernelManager>();
        mockKernelManager
            .GetInactiveKernelKeys(Arg.Any<TimeSpan>())
            .Returns(Array.Empty<string>());

        var service = new KernelCleanupService(
            mockKernelManager,
            NullLogger<KernelCleanupService>.Instance,
            BuildConfig());

        // Act
        await RunServiceAsync(service);

        // Assert — no release calls when no inactive keys
        await mockKernelManager.DidNotReceive().ReleaseUserKernelAsync(
            Arg.Any<string>(),
            Arg.Any<string?>(),
            Arg.Any<bool>());
    }

    // ---------------------------------------------------------------------------
    // Test 4: MaxInactiveTimeMinutes config value flows to GetInactiveKernelKeys
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task ExecuteAsync_PassesCorrectThreshold_ToGetInactiveKernelKeys()
    {
        // Arrange — use 60 minutes as the configured threshold
        const int expectedMinutes = 60;

        var mockKernelManager = Substitute.For<IKernelManager>();
        mockKernelManager
            .GetInactiveKernelKeys(Arg.Any<TimeSpan>())
            .Returns(Array.Empty<string>());

        var service = new KernelCleanupService(
            mockKernelManager,
            NullLogger<KernelCleanupService>.Instance,
            BuildConfig(cleanupIntervalMinutes: 0, maxInactiveTimeMinutes: expectedMinutes));

        // Act
        await RunServiceAsync(service);

        // Assert — the TimeSpan passed to GetInactiveKernelKeys equals MaxInactiveTimeMinutes config value
        mockKernelManager.Received().GetInactiveKernelKeys(
            Arg.Is<TimeSpan>(t => t == TimeSpan.FromMinutes(expectedMinutes)));
    }
}
