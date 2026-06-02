// Copyright (c) Microsoft. All rights reserved.

using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Filters;

/// <summary>Logs every kernel function invocation with timing and usage metadata.</summary>
public sealed class FunctionInvocationLoggingFilter : IFunctionInvocationFilter
{
    private readonly ILogger<FunctionInvocationLoggingFilter> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="FunctionInvocationLoggingFilter"/>.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public FunctionInvocationLoggingFilter(ILogger<FunctionInvocationLoggingFilter> logger)
    {
        this._logger = logger;
    }

    /// <inheritdoc/>
    public async Task OnFunctionInvocationAsync(
        FunctionInvocationContext context,
        Func<FunctionInvocationContext, Task> next)
    {
        this._logger.LogDebug(
            "SK function invoking: {Plugin}.{Function}",
            context.Function.PluginName,
            context.Function.Name);

        await next(context);

        // Non-LLM function invocations (plugin tools called via FunctionChoiceBehavior.Auto,
        // template calls, etc.) populate Metadata but without a "Usage" key. The bare indexer
        // throws KeyNotFoundException — protect with TryGetValue (mirrors TokenUtils.cs:67).
        object? usage = null;
        context.Result?.Metadata?.TryGetValue("Usage", out usage);
        this._logger.LogDebug(
            "SK function completed: {Plugin}.{Function}, usage: {Usage}",
            context.Function.PluginName,
            context.Function.Name,
            usage);
    }
}
