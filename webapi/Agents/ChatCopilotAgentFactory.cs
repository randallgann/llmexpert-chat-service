// Copyright (c) Microsoft. All rights reserved.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Agents;

/// <summary>
/// Factory implementation that constructs <see cref="ChatCopilotAgent"/> per-request
/// using <see cref="ActivatorUtilities"/> so that DI-registered dependencies resolve
/// from the current request scope while the per-user <see cref="Kernel"/> is supplied
/// at runtime by the caller (e.g., ChatController after obtaining it from IKernelManager).
/// </summary>
/// <remarks>
/// Registered as Scoped in DI (see Phase 5 — Agent path in ServiceExtensions.cs).
/// <see cref="ChatCopilotAgent"/> itself is NOT registered in DI — only this factory is.
/// </remarks>
internal sealed class ChatCopilotAgentFactory : IChatCopilotAgentFactory
{
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Initializes a new instance of <see cref="ChatCopilotAgentFactory"/>.
    /// </summary>
    /// <param name="serviceProvider">The scoped service provider for the current request.</param>
    public ChatCopilotAgentFactory(IServiceProvider serviceProvider)
    {
        this._serviceProvider = serviceProvider;
    }

    /// <inheritdoc/>
    public ChatCopilotAgent Create(Kernel kernel)
    {
        return ActivatorUtilities.CreateInstance<ChatCopilotAgent>(this._serviceProvider, kernel);
    }
}
