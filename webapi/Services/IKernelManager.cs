// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Services;

using System;
using System.Collections.Generic;
using Microsoft.SemanticKernel;

/// <summary>
/// Interface for managing user-specific kernel instances.
/// </summary>
public interface IKernelManager
{
    /// <summary>
    /// Get a kernel for a specific user and context.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">The context ID (e.g., channelId or other identifier). If null, uses a default context.</param>
    /// <param name="contextName">Optional human-readable context name (e.g., YouTube channel name). Used when creating a new kernel.</param>
    /// <returns>A kernel for the user.</returns>
    Task<Kernel> GetUserKernelAsync(string userId, string? contextId = null, string? contextName = null);

    /// <summary>
    /// Release a kernel for a specific user and context.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">The context ID. If null, releases only the default context.</param>
    /// <param name="releaseAllUserContexts">If true, releases all kernels for the user regardless of contextId.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    Task ReleaseUserKernelAsync(string userId, string? contextId = null, bool releaseAllUserContexts = false);

    /// <summary>
    /// Clear all kernels from memory.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    Task ClearAllKernelsAsync();

    /// <summary>
    /// Get composite keys ("userId:contextId") for kernels that have been inactive
    /// longer than the specified threshold.
    /// </summary>
    /// <param name="inactiveThreshold">The maximum allowed inactive duration.</param>
    /// <returns>Composite keys of inactive kernels formatted as "userId:contextId".</returns>
    IEnumerable<string> GetInactiveKernelKeys(TimeSpan inactiveThreshold);

    /// <summary>
    /// Delete Qdrant collections for a user.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">Optional context ID. If null, only deletes the default context collection.</param>
    /// <param name="deleteAllUserContexts">If true, deletes all collections for the user regardless of contextId.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task DeleteUserCollectionsAsync(string userId, string? contextId = null, bool deleteAllUserContexts = false);
}
