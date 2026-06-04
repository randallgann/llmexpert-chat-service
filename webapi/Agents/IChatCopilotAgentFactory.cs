// Copyright (c) Microsoft. All rights reserved.

using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Agents;

/// <summary>
/// Factory interface for creating <see cref="ChatCopilotAgent"/> instances per-request.
/// The factory is registered as Scoped so the runtime-supplied <see cref="Kernel"/>
/// can be injected at construction time while all other dependencies resolve from DI.
/// </summary>
internal interface IChatCopilotAgentFactory
{
    /// <summary>
    /// Creates a new <see cref="ChatCopilotAgent"/> using the provided per-request kernel.
    /// All other constructor parameters are resolved from the DI container.
    /// </summary>
    /// <param name="kernel">The per-user, per-context kernel obtained from <c>IKernelManager</c>.</param>
    /// <returns>A fully-constructed <see cref="ChatCopilotAgent"/> ready to process a chat request.</returns>
    ChatCopilotAgent Create(Kernel kernel);
}
