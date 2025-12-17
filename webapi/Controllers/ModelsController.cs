// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Models.Kernel;
using CopilotChat.WebApi.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CopilotChat.WebApi.Controllers;

/// <summary>
/// Controller for retrieving available LLM models.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class ModelsController : ControllerBase
{
    private readonly IOptions<AvailableModelsOptions> _modelsOptions;
    private readonly ILogger<ModelsController> _logger;

    /// <summary>
    /// Initializes a new instance of the ModelsController class.
    /// </summary>
    /// <param name="modelsOptions">The available models options.</param>
    /// <param name="logger">The logger.</param>
    public ModelsController(
        IOptions<AvailableModelsOptions> modelsOptions,
        ILogger<ModelsController> logger)
    {
        this._modelsOptions = modelsOptions;
        this._logger = logger;
    }

    /// <summary>
    /// Get list of available LLM models.
    /// </summary>
    /// <returns>List of available models with their configurations.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IEnumerable<AvailableModel>> GetAvailableModels()
    {
        this._logger.LogDebug("Retrieving available models list");
        return this.Ok(this._modelsOptions.Value.Models);
    }

    /// <summary>
    /// Get details for a specific model by ID.
    /// </summary>
    /// <param name="modelId">The model ID to retrieve.</param>
    /// <returns>The model details if found.</returns>
    [HttpGet("{modelId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<AvailableModel> GetModel(string modelId)
    {
        var model = this._modelsOptions.Value.Models
            .FirstOrDefault(m => m.Id.Equals(modelId, StringComparison.OrdinalIgnoreCase));

        if (model == null)
        {
            this._logger.LogWarning("Model '{ModelId}' not found", modelId);
            return this.NotFound(new { error = $"Model '{modelId}' not found" });
        }

        return this.Ok(model);
    }

    /// <summary>
    /// Get the default model ID.
    /// </summary>
    /// <returns>The default model ID from configuration.</returns>
    [HttpGet("default")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<object> GetDefaultModel()
    {
        var defaultModelId = this._modelsOptions.Value.DefaultModelId;
        var defaultModel = this._modelsOptions.Value.Models
            .FirstOrDefault(m => m.Id.Equals(defaultModelId, StringComparison.OrdinalIgnoreCase));

        return this.Ok(new
        {
            defaultModelId = defaultModelId,
            model = defaultModel
        });
    }

    /// <summary>
    /// Get models grouped by provider.
    /// </summary>
    /// <returns>Models organized by their provider.</returns>
    [HttpGet("by-provider")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<object> GetModelsByProvider()
    {
        var modelsByProvider = this._modelsOptions.Value.Models
            .GroupBy(m => m.Provider)
            .ToDictionary(
                g => g.Key,
                g => g.ToList()
            );

        return this.Ok(modelsByProvider);
    }
}
