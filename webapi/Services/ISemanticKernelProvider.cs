// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Services;

using CopilotChat.WebApi.Models.Kernel;
using Microsoft.SemanticKernel;

/// <summary>
/// Interface for providing Semantic Kernel instances.
/// </summary>
public interface ISemanticKernelProvider
{
    /// <summary>
    /// Get a kernel with default configuration.
    /// </summary>
    /// <returns>A kernel with default configuration.</returns>
    Kernel GetCompletionKernel();

    /// <summary>
    /// Get a kernel with user-specific configuration.
    /// </summary>
    /// <param name="userConfig">The user-specific kernel configuration.</param>
    /// <returns>A kernel with user-specific configuration.</returns>
    Kernel GetCompletionKernel(UserKernelConfig userConfig);
}
