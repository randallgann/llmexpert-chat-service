// Copyright (c) Microsoft. All rights reserved.

using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Filters;

/// <summary>Logs auto-invoked function calls from LLM tool-call loop.</summary>
public sealed class AutoFunctionInvocationLoggingFilter : IAutoFunctionInvocationFilter
{
    private readonly ILogger<AutoFunctionInvocationLoggingFilter> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="AutoFunctionInvocationLoggingFilter"/>.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public AutoFunctionInvocationLoggingFilter(ILogger<AutoFunctionInvocationLoggingFilter> logger)
    {
        this._logger = logger;
    }

    /// <inheritdoc/>
    public async Task OnAutoFunctionInvocationAsync(
        AutoFunctionInvocationContext context,
        Func<AutoFunctionInvocationContext, Task> next)
    {
        this._logger.LogDebug(
            "Auto function call: {Plugin}.{Function} (iteration {Index})",
            context.Function.PluginName,
            context.Function.Name,
            context.FunctionCallIndex);

        await next(context);

        // context.Terminate = true; // Uncomment to add a safety circuit-breaker
    }
}
