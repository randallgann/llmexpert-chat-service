// Copyright (c) Microsoft. All rights reserved.

using System.ComponentModel.DataAnnotations;

namespace CopilotChat.WebApi.Options;

/// <summary>
/// Configuration options for the Chat Copilot service.
/// </summary>
public class ServiceOptions
{
    public const string PropertyName = "Service";

    /// <summary>
    /// Timeout limit on requests to the service in seconds.
    /// </summary>
    [Range(0, int.MaxValue)]
    public double? TimeoutLimitInS { get; set; }

    /// <summary>
    /// Configuration Key Vault URI
    /// </summary>
    [Url]
    public string? KeyVault { get; set; }

    /// <summary>
    /// Local directory from which to load semantic plugins.
    /// </summary>
    public string? SemanticPluginsDirectory { get; set; }

    /// <summary>
    /// Local directory from which to load native plugins.
    /// </summary>
    public string? NativePluginsDirectory { get; set; }

    /// <summary>
    /// Setting indicating if the site is undergoing maintenance.
    /// </summary>
    public bool InMaintenance { get; set; }

    /// <summary>
    /// Feature flag enabling the Phase 5 agent orchestration path in ChatController.
    /// When <c>false</c> (default), the existing ChatPlugin path is used; when <c>true</c>,
    /// <see cref="CopilotChat.WebApi.Agents.ChatCopilotAgent"/> is invoked via
    /// <see cref="CopilotChat.WebApi.Agents.IChatCopilotAgentFactory"/>.
    /// Bound from configuration key <c>Service:UseAgentOrchestration</c>.
    /// Default: <c>false</c> — production behavior is unchanged until flag is explicitly set.
    /// </summary>
    public bool UseAgentOrchestration { get; set; }
}
