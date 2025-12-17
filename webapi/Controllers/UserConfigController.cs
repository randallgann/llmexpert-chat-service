// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Auth;
using CopilotChat.WebApi.Models.Kernel;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CopilotChat.WebApi.Controllers;

/// <summary>
/// Controller for managing user-specific kernel configurations.
/// </summary>
[ApiController]
public class UserConfigController : ControllerBase
{
    private readonly IUserKernelConfigRepository _configRepository;
    private readonly IAuthInfo _authInfo;
    private readonly IKernelManager _kernelManager;
    private readonly IOptions<AvailableModelsOptions> _modelsOptions;
    private readonly ILogger<UserConfigController> _logger;

    /// <summary>
    /// Initializes a new instance of the UserConfigController class.
    /// </summary>
    /// <param name="configRepository">The user kernel config repository.</param>
    /// <param name="authInfo">The auth info.</param>
    /// <param name="kernelManager">The kernel manager.</param>
    /// <param name="modelsOptions">The available models options.</param>
    /// <param name="logger">The logger.</param>
    public UserConfigController(
        IUserKernelConfigRepository configRepository,
        IAuthInfo authInfo,
        IKernelManager kernelManager,
        IOptions<AvailableModelsOptions> modelsOptions,
        ILogger<UserConfigController> logger)
    {
        this._configRepository = configRepository;
        this._authInfo = authInfo;
        this._kernelManager = kernelManager;
        this._modelsOptions = modelsOptions;
        this._logger = logger;
    }

    /// <summary>
    /// Get the current user's kernel configuration for a specific context.
    /// </summary>
    /// <param name="contextId">Optional context ID (e.g., channelId). If not provided, returns the default context.</param>
    /// <returns>The user's kernel configuration, or a default configuration if none exists.</returns>
    [Route("userconfig")]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUserConfigAsync([FromQuery] string? contextId = null)
    {
        var userId = this._authInfo.UserId;
        var config = await this._configRepository.GetConfigAsync(userId, contextId);
        
        if (config == null)
        {
            // Return a default config if none exists
            config = new UserKernelConfig
            {
                UserId = userId,
                ContextId = contextId ?? "default",
                Settings = new Dictionary<string, object>(),
                CompletionOptions = new LLMOptions(),
                EmbeddingOptions = new LLMOptions(),
                EnabledPlugins = new List<string>(),
                ApiKeys = new Dictionary<string, string>(),
                ContextSettings = new Dictionary<string, object>()
            };
        }
        
        return this.Ok(config);
    }

    /// <summary>
    /// Get all configurations for the current user.
    /// </summary>
    /// <returns>List of all user configurations.</returns>
    [Route("userconfig/all")]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAllUserConfigsAsync()
    {
        var userId = this._authInfo.UserId;
        var configs = await this._configRepository.GetUserConfigsAsync(userId);
        
        return this.Ok(configs);
    }

    /// <summary>
    /// Update the current user's kernel configuration.
    /// </summary>
    /// <param name="config">The new configuration.</param>
    /// <returns>The updated configuration.</returns>
    [Route("userconfig")]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateUserConfigAsync([FromBody] UserKernelConfig config)
    {
        var userId = this._authInfo.UserId;

        // Ensure the config is for the current user
        if (config.UserId != userId)
        {
            return this.BadRequest("User ID in configuration does not match authenticated user.");
        }

        // Validate and populate CompletionOptions from SelectedModelId if provided
        if (!string.IsNullOrEmpty(config.SelectedModelId))
        {
            var validationResult = this.ValidateAndApplySelectedModel(config);
            if (validationResult != null)
            {
                return validationResult;
            }
        }

        // Save the config
        await this._configRepository.SaveConfigAsync(config);

        // Release the current kernel so a new one will be created with the updated config
        await this._kernelManager.ReleaseUserKernelAsync(userId, config.ContextId);

        this._logger.LogInformation("Updated kernel configuration for user {UserId} with context {ContextId}",
            userId, config.ContextId);

        return this.Ok(config);
    }

    /// <summary>
    /// Update only the selected model for a specific context.
    /// </summary>
    /// <param name="request">The model selection request.</param>
    /// <returns>The updated configuration.</returns>
    [Route("userconfig/model")]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateSelectedModelAsync([FromBody] UpdateSelectedModelRequest request)
    {
        var userId = this._authInfo.UserId;
        var contextId = request.ContextId ?? "default";

        // Get existing config or create a new one
        var config = await this._configRepository.GetConfigAsync(userId, contextId);
        if (config == null)
        {
            config = new UserKernelConfig
            {
                Id = Guid.NewGuid().ToString(),
                UserId = userId,
                ContextId = contextId,
                Settings = new Dictionary<string, object>(),
                CompletionOptions = new LLMOptions(),
                EmbeddingOptions = new LLMOptions(),
                EnabledPlugins = new List<string>(),
                ApiKeys = new Dictionary<string, string>(),
                ContextSettings = new Dictionary<string, object>()
            };
        }

        // Set the selected model
        config.SelectedModelId = request.ModelId;

        // Validate and populate CompletionOptions from SelectedModelId
        var validationResult = this.ValidateAndApplySelectedModel(config);
        if (validationResult != null)
        {
            return validationResult;
        }

        config.UpdatedOn = DateTimeOffset.UtcNow;

        // Save the config
        await this._configRepository.SaveConfigAsync(config);

        // Release the current kernel so a new one will be created with the updated config
        await this._kernelManager.ReleaseUserKernelAsync(userId, contextId);

        this._logger.LogInformation("Updated selected model to {ModelId} for user {UserId} with context {ContextId}",
            request.ModelId, userId, contextId);

        return this.Ok(new
        {
            success = true,
            selectedModelId = config.SelectedModelId,
            completionOptions = config.CompletionOptions,
            contextId = contextId
        });
    }

    /// <summary>
    /// Get the current selected model for a specific context.
    /// </summary>
    /// <param name="contextId">Optional context ID.</param>
    /// <returns>The current model selection.</returns>
    [Route("userconfig/model")]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSelectedModelAsync([FromQuery] string? contextId = null)
    {
        var userId = this._authInfo.UserId;
        var config = await this._configRepository.GetConfigAsync(userId, contextId);

        var selectedModelId = config?.SelectedModelId;
        AvailableModel? selectedModel = null;

        if (!string.IsNullOrEmpty(selectedModelId))
        {
            selectedModel = this._modelsOptions.Value.Models
                .FirstOrDefault(m => m.Id.Equals(selectedModelId, StringComparison.OrdinalIgnoreCase));
        }

        // If no model selected, return default
        if (selectedModel == null)
        {
            var defaultModelId = this._modelsOptions.Value.DefaultModelId;
            selectedModel = this._modelsOptions.Value.Models
                .FirstOrDefault(m => m.Id.Equals(defaultModelId, StringComparison.OrdinalIgnoreCase));
            selectedModelId = defaultModelId;
        }

        return this.Ok(new
        {
            contextId = contextId ?? "default",
            selectedModelId = selectedModelId,
            model = selectedModel,
            isDefault = config?.SelectedModelId == null
        });
    }

    /// <summary>
    /// Validates the selected model ID and populates CompletionOptions from it.
    /// </summary>
    /// <param name="config">The configuration to validate and update.</param>
    /// <returns>A BadRequest result if validation fails, null if successful.</returns>
    private IActionResult? ValidateAndApplySelectedModel(UserKernelConfig config)
    {
        if (string.IsNullOrEmpty(config.SelectedModelId))
        {
            return null;
        }

        var selectedModel = this._modelsOptions.Value.Models
            .FirstOrDefault(m => m.Id.Equals(config.SelectedModelId, StringComparison.OrdinalIgnoreCase));

        if (selectedModel == null)
        {
            this._logger.LogWarning("Invalid model ID: {ModelId}", config.SelectedModelId);
            return this.BadRequest(new
            {
                error = $"Invalid model ID: {config.SelectedModelId}",
                availableModels = this._modelsOptions.Value.Models.Select(m => new { m.Id, m.DisplayName })
            });
        }

        // Auto-populate CompletionOptions from the selected model
        config.CompletionOptions ??= new LLMOptions();
        config.CompletionOptions.Provider = selectedModel.Provider;
        config.CompletionOptions.ModelId = selectedModel.ModelId;

        return null;
    }

    /// <summary>
    /// Reset a specific context configuration for the current user.
    /// </summary>
    /// <param name="contextId">Optional context ID to reset. If not provided, resets only the default context.</param>
    /// <returns>A success indication.</returns>
    [Route("userconfig/reset")]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ResetUserConfigAsync([FromQuery] string? contextId = null)
    {
        var userId = this._authInfo.UserId;
        
        // Delete the config for the specified context
        await this._configRepository.DeleteConfigAsync(userId, contextId);
        
        // Release the current kernel for this context so a new one will be created with the default config
        await this._kernelManager.ReleaseUserKernelAsync(userId, contextId);
        
        this._logger.LogInformation("Reset kernel configuration for user {UserId} with context {ContextId}", 
            userId, contextId ?? "default");
        
        return this.Ok(new { success = true });
    }

    /// <summary>
    /// Reset all configurations for the current user.
    /// </summary>
    /// <returns>A success indication.</returns>
    [Route("userconfig/resetall")]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ResetAllUserConfigsAsync()
    {
        var userId = this._authInfo.UserId;
        
        // Delete all configs for this user
        await this._configRepository.DeleteAllUserConfigsAsync(userId);
        
        // Release all kernels for this user
        await this._kernelManager.ReleaseUserKernelAsync(userId, null, true);
        
        this._logger.LogInformation("Reset all kernel configurations for user {UserId}", userId);
        
        return this.Ok(new { success = true });
    }

    /// <summary>
    /// Get the system description for a specific context.
    /// </summary>
    /// <param name="contextId">Optional context ID (e.g., channelId). If not provided, returns the default context.</param>
    /// <returns>The system description for the context.</returns>
    [Route("userconfig/systemdescription")]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSystemDescriptionAsync([FromQuery] string? contextId = null)
    {
        var userId = this._authInfo.UserId;
        var config = await this._configRepository.GetConfigAsync(userId, contextId);
        
        var systemDescription = config?.SystemDescription;
        
        return this.Ok(new { 
            contextId = contextId ?? "default",
            systemDescription = systemDescription,
            hasCustomSystemDescription = !string.IsNullOrEmpty(systemDescription)
        });
    }

    /// <summary>
    /// Update the system description for a specific context.
    /// </summary>
    /// <param name="request">The system description update request.</param>
    /// <returns>The updated system description.</returns>
    [Route("userconfig/systemdescription")]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateSystemDescriptionAsync([FromBody] UpdateSystemDescriptionRequest request)
    {
        var userId = this._authInfo.UserId;
        var contextId = request.ContextId ?? "default";
        
        // Get existing config or create a new one
        var config = await this._configRepository.GetConfigAsync(userId, contextId);
        if (config == null)
        {
            config = new UserKernelConfig
            {
                Id = Guid.NewGuid().ToString(),
                UserId = userId,
                ContextId = contextId,
                Settings = new Dictionary<string, object>(),
                CompletionOptions = new LLMOptions(),
                EmbeddingOptions = new LLMOptions(),
                EnabledPlugins = new List<string>(),
                ApiKeys = new Dictionary<string, string>(),
                ContextSettings = new Dictionary<string, object>()
            };
        }
        
        // Update the system description
        config.SystemDescription = request.SystemDescription;
        config.UpdatedOn = DateTimeOffset.UtcNow;
        
        // Save the config
        await this._configRepository.SaveConfigAsync(config);
        
        // Release the current kernel so a new one will be created with the updated config
        await this._kernelManager.ReleaseUserKernelAsync(userId, contextId);
        
        this._logger.LogInformation("Updated system description for user {UserId} with context {ContextId}", 
            userId, contextId);
        
        return this.Ok(new { 
            contextId = contextId,
            systemDescription = config.SystemDescription,
            safeSystemDescription = config.SafeSystemDescription
        });
    }

    /// <summary>
    /// Reset the system description for a specific context to the default.
    /// </summary>
    /// <param name="contextId">Optional context ID to reset. If not provided, resets the default context.</param>
    /// <returns>A success indication.</returns>
    [Route("userconfig/systemdescription/reset")]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ResetSystemDescriptionAsync([FromQuery] string? contextId = null)
    {
        var userId = this._authInfo.UserId;
        contextId ??= "default";
        
        // Get existing config
        var config = await this._configRepository.GetConfigAsync(userId, contextId);
        if (config != null)
        {
            // Clear the system description to use default
            config.SystemDescription = null;
            config.UpdatedOn = DateTimeOffset.UtcNow;
            
            // Save the config
            await this._configRepository.SaveConfigAsync(config);
            
            // Release the current kernel so a new one will be created with the default config
            await this._kernelManager.ReleaseUserKernelAsync(userId, contextId);
        }
        
        this._logger.LogInformation("Reset system description for user {UserId} with context {ContextId}", 
            userId, contextId);
        
        return this.Ok(new { 
            success = true,
            contextId = contextId,
            message = "System description reset to default"
        });
    }
}

/// <summary>
/// Request model for updating system description.
/// </summary>
public class UpdateSystemDescriptionRequest
{
    /// <summary>
    /// The context ID for the system description.
    /// </summary>
    public string? ContextId { get; set; }

    /// <summary>
    /// The new system description.
    /// </summary>
    public string? SystemDescription { get; set; }
}

/// <summary>
/// Request model for updating the selected model.
/// </summary>
public class UpdateSelectedModelRequest
{
    /// <summary>
    /// The context ID for the model selection.
    /// </summary>
    public string? ContextId { get; set; }

    /// <summary>
    /// The model ID from the AvailableModels configuration.
    /// </summary>
    public string ModelId { get; set; } = string.Empty;
}