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

        var usage = context.Result?.Metadata?["Usage"];
        this._logger.LogDebug(
            "SK function completed: {Plugin}.{Function}, usage: {Usage}",
            context.Function.PluginName,
            context.Function.Name,
            usage);
    }
}
