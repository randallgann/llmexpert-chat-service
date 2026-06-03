// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Filters;
using CopilotChat.WebApi.Models.Kernel;
using CopilotChat.WebApi.Options;
using Microsoft.Extensions.Options;
using Microsoft.KernelMemory;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using OpenAI;

#pragma warning disable SKEXP0070 // Google AI connector is experimental

namespace CopilotChat.WebApi.Services;

/// <summary>
/// Provider for creating and configuring Semantic Kernel instances.
/// Supports multiple AI providers: OpenAI, Azure OpenAI, Google Gemini, Anthropic Claude, and xAI Grok.
/// </summary>
public class SemanticKernelProvider : ISemanticKernelProvider
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<SemanticKernelProvider> _logger;
    private readonly Kernel _defaultKernel;

    /// <summary>
    /// Initializes a new instance of the SemanticKernelProvider class.
    /// </summary>
    /// <param name="serviceProvider">The service provider.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="logger">The logger.</param>
    public SemanticKernelProvider(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<SemanticKernelProvider> logger)
    {
        this._serviceProvider = serviceProvider;
        this._configuration = configuration;
        this._httpClientFactory = httpClientFactory;
        this._logger = logger;
        this._defaultKernel = this.InitializeCompletionKernel(null);
    }

    /// <summary>
    /// Get a kernel with default configuration.
    /// </summary>
    /// <returns>A kernel with default configuration.</returns>
    public Kernel GetCompletionKernel() => this._defaultKernel.Clone();

    /// <summary>
    /// Get a kernel with user-specific configuration.
    /// </summary>
    /// <param name="userConfig">The user-specific kernel configuration.</param>
    /// <returns>A kernel with user-specific configuration.</returns>
    public Kernel GetCompletionKernel(UserKernelConfig userConfig) => this.InitializeCompletionKernel(userConfig);

    /// <summary>
    /// Initialize a kernel with user-specific or default configuration.
    /// </summary>
    /// <param name="userConfig">Optional user-specific kernel configuration.</param>
    /// <returns>An initialized kernel.</returns>
    private Kernel InitializeCompletionKernel(UserKernelConfig? userConfig)
    {
        var builder = Kernel.CreateBuilder();

        builder.Services.AddLogging();

        // Register SK filter pipeline (FLT-01, FLT-02, FLT-03)
        builder.Services.AddSingleton<IFunctionInvocationFilter, FunctionInvocationLoggingFilter>();
        builder.Services.AddSingleton<IPromptRenderFilter, PromptRenderLoggingFilter>();
        builder.Services.AddSingleton<IAutoFunctionInvocationFilter, AutoFunctionInvocationLoggingFilter>();

        var memoryOptions = this._serviceProvider.GetRequiredService<IOptions<KernelMemoryConfig>>().Value;

        // Apply user config or use default
        var kernelConfig = this.ApplyDefaultOrUserConfig(userConfig);

        // Determine which provider to use:
        // 1. User's CompletionOptions.Provider (if set)
        // 2. Global TextGeneratorType from KernelMemory config
        var selectedProvider = !string.IsNullOrEmpty(kernelConfig.CompletionOptions?.Provider)
            ? kernelConfig.CompletionOptions.Provider
            : memoryOptions.TextGeneratorType;

        this._logger.LogDebug("Initializing kernel with provider: {Provider}", selectedProvider);

        switch (selectedProvider)
        {
            case string x when x.Equals("AzureOpenAI", StringComparison.OrdinalIgnoreCase):
            case string y when y.Equals("AzureOpenAIText", StringComparison.OrdinalIgnoreCase):
                this.RegisterAzureOpenAIService(builder, kernelConfig, memoryOptions);
                break;

            case string x when x.Equals("OpenAI", StringComparison.OrdinalIgnoreCase):
                this.RegisterOpenAIService(builder, kernelConfig, memoryOptions);
                break;

            case string x when x.Equals("Google", StringComparison.OrdinalIgnoreCase):
            case string y when y.Equals("GoogleAI", StringComparison.OrdinalIgnoreCase):
            case string z when z.Equals("Gemini", StringComparison.OrdinalIgnoreCase):
                this.RegisterGoogleAIService(builder, kernelConfig);
                break;

            case string x when x.Equals("Anthropic", StringComparison.OrdinalIgnoreCase):
            case string y when y.Equals("Claude", StringComparison.OrdinalIgnoreCase):
                this.RegisterAnthropicService(builder, kernelConfig);
                break;

            case string x when x.Equals("xAI", StringComparison.OrdinalIgnoreCase):
            case string y when y.Equals("Grok", StringComparison.OrdinalIgnoreCase):
                this.RegisterXAIService(builder, kernelConfig);
                break;

            default:
                throw new ArgumentException($"Invalid provider '{selectedProvider}'. Supported providers are 'OpenAI', 'AzureOpenAI', 'Google', 'Anthropic', and 'xAI'.");
        }

        return builder.Build();
    }

    /// <summary>
    /// Register OpenAI chat completion service.
    /// </summary>
    private void RegisterOpenAIService(IKernelBuilder builder, UserKernelConfig kernelConfig, KernelMemoryConfig memoryOptions)
    {
        var openAIOptions = memoryOptions.GetServiceConfig<OpenAIConfig>(this._configuration, "OpenAI");

        // Apply user-specific overrides if available
        var openAiModelId = kernelConfig.CompletionOptions?.ModelId ?? openAIOptions.TextModel;
        var openAiApiKey = kernelConfig.ApiKeys.TryGetValue("OpenAI", out var openAiKey) ? openAiKey : openAIOptions.APIKey;

        // Ensure we have a valid model ID
        if (string.IsNullOrWhiteSpace(openAiModelId))
        {
            openAiModelId = "gpt-4o"; // Default to gpt-4o if not specified
        }

        this._logger.LogDebug("Registering OpenAI service with model: {ModelId}", openAiModelId);

#pragma warning disable CA2000 // No need to dispose of HttpClient instances from IHttpClientFactory
        builder.AddOpenAIChatCompletion(
            openAiModelId,
            openAiApiKey,
            serviceId: "openai-completion",
            httpClient: this._httpClientFactory.CreateClient());
#pragma warning restore CA2000
    }

    /// <summary>
    /// Register Azure OpenAI chat completion service.
    /// </summary>
    private void RegisterAzureOpenAIService(IKernelBuilder builder, UserKernelConfig kernelConfig, KernelMemoryConfig memoryOptions)
    {
        var azureAIOptions = memoryOptions.GetServiceConfig<AzureOpenAIConfig>(this._configuration, "AzureOpenAIText");

        // Apply user-specific overrides if available
        var modelId = kernelConfig.CompletionOptions?.ModelId ?? azureAIOptions.Deployment;
        var endpoint = kernelConfig.CompletionOptions?.Endpoint ?? azureAIOptions.Endpoint;
        var apiKey = kernelConfig.ApiKeys.TryGetValue("AzureOpenAI", out var key) ? key : azureAIOptions.APIKey;

        // Ensure we have a valid model ID
        if (string.IsNullOrWhiteSpace(modelId))
        {
            modelId = "gpt-4"; // Default to gpt-4 if not specified
        }

        this._logger.LogDebug("Registering Azure OpenAI service with model: {ModelId}", modelId);

#pragma warning disable CA2000 // No need to dispose of HttpClient instances from IHttpClientFactory
        builder.AddAzureOpenAIChatCompletion(
            modelId,
            endpoint,
            apiKey,
            serviceId: "azure-completion",
            httpClient: this._httpClientFactory.CreateClient());
#pragma warning restore CA2000
    }

    /// <summary>
    /// Register Google AI (Gemini) chat completion service.
    /// </summary>
    private void RegisterGoogleAIService(IKernelBuilder builder, UserKernelConfig kernelConfig)
    {
        // Get Google AI options from configuration
        var googleOptions = this._configuration.GetSection(GoogleAIOptions.PropertyName).Get<GoogleAIOptions>()
            ?? new GoogleAIOptions();

        // Apply user-specific overrides if available
        var modelId = kernelConfig.CompletionOptions?.ModelId ?? googleOptions.TextModel;
        var apiKey = kernelConfig.ApiKeys.TryGetValue("Google", out var key) ? key : googleOptions.ApiKey;

        // Ensure we have a valid model ID
        if (string.IsNullOrWhiteSpace(modelId))
        {
            modelId = "gemini-1.5-pro"; // Default to gemini-1.5-pro if not specified
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Google AI API key is required but not configured. Set it in appsettings.json under GoogleAI:ApiKey or provide a user API key.");
        }

        this._logger.LogDebug("Registering Google AI service with model: {ModelId}", modelId);

#pragma warning disable CA2000 // No need to dispose of HttpClient instances from IHttpClientFactory
        builder.AddGoogleAIGeminiChatCompletion(
            modelId: modelId,
            apiKey: apiKey,
            serviceId: "google-completion",
            httpClient: this._httpClientFactory.CreateClient());
#pragma warning restore CA2000
    }

    /// <summary>
    /// Register Anthropic (Claude) chat completion service.
    /// Note: Anthropic doesn't have an official Semantic Kernel connector, so we use a custom service.
    /// </summary>
    private void RegisterAnthropicService(IKernelBuilder builder, UserKernelConfig kernelConfig)
    {
        // Get Anthropic options from configuration
        var anthropicOptions = this._configuration.GetSection(AnthropicOptions.PropertyName).Get<AnthropicOptions>()
            ?? new AnthropicOptions();

        // Apply user-specific overrides if available
        var modelId = kernelConfig.CompletionOptions?.ModelId ?? anthropicOptions.TextModel;
        var apiKey = kernelConfig.ApiKeys.TryGetValue("Anthropic", out var key) ? key : anthropicOptions.ApiKey;

        // Ensure we have a valid model ID
        if (string.IsNullOrWhiteSpace(modelId))
        {
            modelId = "claude-sonnet-4-5-20250929"; // Default to Claude 4.5 Sonnet
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Anthropic API key is required but not configured. Set it in appsettings.json under Anthropic:ApiKey or provide a user API key.");
        }

        this._logger.LogDebug("Registering Anthropic service with model: {ModelId}", modelId);

        // Register the custom Anthropic chat completion service
        builder.Services.AddSingleton<Microsoft.SemanticKernel.ChatCompletion.IChatCompletionService>(sp =>
            new AnthropicChatCompletionService(
                modelId: modelId,
                apiKey: apiKey,
                httpClientFactory: this._httpClientFactory,
                logger: sp.GetService<ILogger<AnthropicChatCompletionService>>()));
    }

    /// <summary>
    /// Register xAI (Grok) chat completion service.
    /// xAI's API is compatible with OpenAI's API format, so we use the OpenAI connector with a custom base URL.
    /// </summary>
    private void RegisterXAIService(IKernelBuilder builder, UserKernelConfig kernelConfig)
    {
        // Get xAI options from configuration
        var xaiOptions = this._configuration.GetSection(XAIOptions.PropertyName).Get<XAIOptions>()
            ?? new XAIOptions();

        // Apply user-specific overrides if available
        var modelId = kernelConfig.CompletionOptions?.ModelId ?? xaiOptions.TextModel;
        var apiKey = kernelConfig.ApiKeys.TryGetValue("xAI", out var key) ? key : xaiOptions.ApiKey;
        var baseUrl = xaiOptions.BaseUrl;

        // Ensure we have a valid model ID
        if (string.IsNullOrWhiteSpace(modelId))
        {
            modelId = "grok-beta"; // Default to grok-beta
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("xAI API key is required but not configured. Set it in appsettings.json under XAI:ApiKey or provide a user API key.");
        }

        this._logger.LogDebug("Registering xAI service with model: {ModelId} and base URL: {BaseUrl}", modelId, baseUrl);

#pragma warning disable CA2000 // No need to dispose of HttpClient instances from IHttpClientFactory
        // Create an OpenAI client configured for xAI's endpoint
        var openAIClientOptions = new OpenAIClientOptions
        {
            Endpoint = new Uri(baseUrl)
        };
        var openAIClient = new OpenAIClient(new System.ClientModel.ApiKeyCredential(apiKey), openAIClientOptions);

        builder.AddOpenAIChatCompletion(
            modelId: modelId,
            openAIClient: openAIClient,
            serviceId: "xai-completion");
#pragma warning restore CA2000
    }

    /// <summary>
    /// Apply user configuration or use default.
    /// </summary>
    /// <param name="userConfig">Optional user-specific kernel configuration.</param>
    /// <returns>The kernel configuration to use.</returns>
    private UserKernelConfig ApplyDefaultOrUserConfig(UserKernelConfig? userConfig)
    {
        if (userConfig != null)
        {
            // Use the user config but make sure all required properties are initialized
            userConfig.Settings ??= new Dictionary<string, object>();
            userConfig.CompletionOptions ??= new LLMOptions();
            userConfig.EmbeddingOptions ??= new LLMOptions();
            userConfig.EnabledPlugins ??= new List<string>();
            userConfig.ApiKeys ??= new Dictionary<string, string>();

            return userConfig;
        }

        // Otherwise create a default config
        return new UserKernelConfig
        {
            Settings = new Dictionary<string, object>(),
            CompletionOptions = new LLMOptions(),
            EmbeddingOptions = new LLMOptions(),
            EnabledPlugins = new List<string>(),
            ApiKeys = new Dictionary<string, string>()
        };
    }
}
