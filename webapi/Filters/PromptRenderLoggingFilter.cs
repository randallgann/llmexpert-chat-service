// Copyright (c) Microsoft. All rights reserved.

using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Filters;

/// <summary>Logs rendered prompts for observability after template evaluation.</summary>
public sealed class PromptRenderLoggingFilter : IPromptRenderFilter
{
    private readonly ILogger<PromptRenderLoggingFilter> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="PromptRenderLoggingFilter"/>.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public PromptRenderLoggingFilter(ILogger<PromptRenderLoggingFilter> logger)
    {
        this._logger = logger;
    }

    /// <inheritdoc/>
    public async Task OnPromptRenderAsync(
        PromptRenderContext context,
        Func<PromptRenderContext, Task> next)
    {
        await next(context);  // RenderedPrompt available only after next()

        this._logger.LogDebug(
            "Prompt rendered for function {Plugin}.{Function}: {Length} chars",
            context.Function.PluginName,
            context.Function.Name,
            context.RenderedPrompt?.Length ?? 0);
    }
}
