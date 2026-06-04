// Copyright (c) Microsoft. All rights reserved.

using System.ComponentModel;
using System.Globalization;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.Utils;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.OpenAI;

namespace CopilotChat.WebApi.Agents;

/// <summary>
/// Agent-callable plugin that exposes audience and user-intent extraction as
/// [KernelFunction] methods.  These are agent-side counterparts to the private
/// helpers inside <c>ChatPlugin</c> (which remain unchanged for the legacy path).
///
/// Registration: Scoped in DI so <c>ActivatorUtilities</c> and the
/// <c>ChatCopilotAgent</c> kernel-clone path can resolve an instance per request.
///
/// Plugin import name used by the agent controller: <c>"Extraction"</c>.
///
/// Source line reference (for cleanup-phase removal todo):
///   Original audience helper — ChatPlugin.cs:401-437 (GetAudienceAsync)
///   Original intent  helper — ChatPlugin.cs:444-483 (GetUserIntentAsync)
/// </summary>
public class ChatExtractionPlugin
{
    private readonly PromptsOptions _promptOptions;
    private readonly ILogger<ChatExtractionPlugin> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="ChatExtractionPlugin"/>.
    /// </summary>
    /// <param name="promptOptions">Prompt template options (audience, intent, completion settings).</param>
    /// <param name="logger">Logger instance.</param>
    public ChatExtractionPlugin(
        IOptions<PromptsOptions> promptOptions,
        ILogger<ChatExtractionPlugin> logger)
    {
        this._promptOptions = promptOptions.Value;
        this._logger = logger;
    }

    // -------------------------------------------------------------------------
    // AGT-05: Audience extraction
    // -------------------------------------------------------------------------

    /// <summary>
    /// Extract the chat audience — the list of participants relevant to the
    /// current user request.  The agent runtime supplies the per-request kernel.
    /// </summary>
    /// <param name="kernel">The per-request kernel (provided automatically by FunctionChoiceBehavior.Auto()).</param>
    /// <param name="arguments">
    ///   Kernel arguments containing the conversation context expected by the
    ///   audience prompt template (e.g., chat history tokens, token budget keys).
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A short audience identifier string, e.g. "List of participants: ...".</returns>
    [KernelFunction("ExtractAudienceAsync"), Description("Extract the chat audience (participants/personas relevant to the user request). Returns a short audience identifier string.")]
    public async Task<string> ExtractAudienceAsync(
        Kernel kernel,
        KernelArguments arguments,
        CancellationToken cancellationToken = default)
    {
        // Mirror of ChatPlugin.GetAudienceAsync (lines 401-437)
        // Clone the arguments to avoid modifying the original context variables.
        KernelArguments audienceContext = new(arguments);

        int historyTokenBudget =
            this._promptOptions.CompletionTokenLimit -
            this._promptOptions.ResponseTokenLimit -
            TokenUtils.TokenCount(
                string.Join("\n\n", new string[]
                {
                    this._promptOptions.SystemAudience,
                    this._promptOptions.SystemAudienceContinuation,
                }));

        audienceContext["tokenLimit"] = historyTokenBudget.ToString(new NumberFormatInfo());

        var completionFunction = kernel.CreateFunctionFromPrompt(
            this._promptOptions.SystemAudienceExtraction,
            this.CreateIntentCompletionSettings(),
            functionName: "SystemAudienceExtraction",
            description: "Extract audience");

        var result = await completionFunction.InvokeAsync(kernel, audienceContext, cancellationToken);

        this._logger.LogInformation("ChatExtractionPlugin.ExtractAudienceAsync completed.");

        return $"List of participants: {result}";
    }

    // -------------------------------------------------------------------------
    // AGT-05: User intent extraction
    // -------------------------------------------------------------------------

    /// <summary>
    /// Extract the user intent from the conversation history.
    /// The agent runtime supplies the per-request kernel.
    /// </summary>
    /// <param name="kernel">The per-request kernel (provided automatically by FunctionChoiceBehavior.Auto()).</param>
    /// <param name="arguments">
    ///   Kernel arguments containing the conversation context expected by the
    ///   intent prompt template (e.g., chat history, token budget, knowledge cutoff).
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A user intent string, e.g. "User intent: ...".</returns>
    [KernelFunction("ExtractUserIntentAsync"), Description("Extract the user intent from the conversation history. Returns a concise user intent string that captures what the user wants the AI to do.")]
    public async Task<string> ExtractUserIntentAsync(
        Kernel kernel,
        KernelArguments arguments,
        CancellationToken cancellationToken = default)
    {
        // Mirror of ChatPlugin.GetUserIntentAsync (lines 444-483)
        // Clone the arguments to avoid modifying the original context variables.
        KernelArguments intentContext = new(arguments);

        int tokenBudget =
            this._promptOptions.CompletionTokenLimit -
            this._promptOptions.ResponseTokenLimit -
            TokenUtils.TokenCount(
                string.Join("\n", new string[]
                {
                    this._promptOptions.SystemPersona,
                    this._promptOptions.SystemIntent,
                    this._promptOptions.SystemIntentContinuation
                }));

        intentContext["tokenLimit"] = tokenBudget.ToString(new NumberFormatInfo());
        intentContext["knowledgeCutoff"] = this._promptOptions.KnowledgeCutoffDate;

        var completionFunction = kernel.CreateFunctionFromPrompt(
            this._promptOptions.SystemIntentExtraction,
            this.CreateIntentCompletionSettings(),
            functionName: "UserIntentExtraction",
            description: "Extract user intent");

        var result = await completionFunction.InvokeAsync(kernel, intentContext, cancellationToken);

        this._logger.LogInformation("ChatExtractionPlugin.ExtractUserIntentAsync completed.");

        return $"User intent: {result}";
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Build <see cref="OpenAIPromptExecutionSettings"/> for intent/audience
    /// completion.  Mirrors <c>ChatPlugin.CreateIntentCompletionSettings</c>
    /// (ChatPlugin.cs:599-610).
    /// </summary>
    private OpenAIPromptExecutionSettings CreateIntentCompletionSettings()
    {
        return new OpenAIPromptExecutionSettings
        {
            MaxTokens = this._promptOptions.ResponseTokenLimit,
            Temperature = this._promptOptions.IntentTemperature,
            TopP = this._promptOptions.IntentTopP,
            FrequencyPenalty = this._promptOptions.IntentFrequencyPenalty,
            PresencePenalty = this._promptOptions.IntentPresencePenalty,
            StopSequences = new string[] { "] bot:" }
        };
    }
}
