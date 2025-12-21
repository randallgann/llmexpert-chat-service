// Copyright (c) Microsoft. All rights reserved.

using System.Collections.Concurrent;
using CopilotChat.WebApi.Extensions;
using CopilotChat.WebApi.Models.Kernel;
using CopilotChat.WebApi.Storage;
using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Services;

/// <summary>
/// Service that manages user-specific kernel instances.
/// </summary>
public class KernelManager : IKernelManager
{
    // Dictionary to store user kernel info, keyed by "userId:contextId"
    private readonly ConcurrentDictionary<string, UserKernelInfo> _userKernels = new();
    private readonly ILogger<KernelManager> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly IUserKernelConfigRepository _configRepository;
    private readonly SemanticKernelProvider _semanticKernelProvider;
    private readonly QdrantCollectionManager _qdrantCollectionManager;

    /// <summary>
    /// Initializes a new instance of the KernelManager class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="serviceProvider">The service provider.</param>
    /// <param name="configRepository">The user kernel config repository.</param>
    /// <param name="semanticKernelProvider">The semantic kernel provider.</param>
    /// <param name="qdrantCollectionManager">The Qdrant collection manager.</param>
    public KernelManager(
        ILogger<KernelManager> logger,
        IServiceProvider serviceProvider,
        IUserKernelConfigRepository configRepository,
        SemanticKernelProvider semanticKernelProvider,
        QdrantCollectionManager qdrantCollectionManager)
    {
        this._logger = logger;
        this._serviceProvider = serviceProvider;
        this._configRepository = configRepository;
        this._semanticKernelProvider = semanticKernelProvider;
        this._qdrantCollectionManager = qdrantCollectionManager;
    }

    /// <inheritdoc/>
    public async Task<Kernel> GetUserKernelAsync(string userId, string? contextId = null, string? contextName = null)
    {
        contextId ??= "default";
        string key = $"{userId}:{contextId}";

        if (!this._userKernels.TryGetValue(key, out var userKernelInfo))
        {
            userKernelInfo = await this.CreateUserKernelInfoAsync(userId, contextId, contextName);
            this._userKernels[key] = userKernelInfo;
        }

        return userKernelInfo.GetKernel();
    }

    /// <inheritdoc/>
    public async Task ReleaseUserKernelAsync(string userId, string? contextId = null, bool releaseAllUserContexts = false)
    {
        if (releaseAllUserContexts)
        {
            // Remove all kernels for this user by finding all keys that start with userId:
            var keysToRemove = this._userKernels.Keys.Where(k => k.StartsWith($"{userId}:", StringComparison.Ordinal)).ToList();
            foreach (var key in keysToRemove)
            {
                this._userKernels.TryRemove(key, out _);
                
                // Extract contextId from the key
                string[] parts = key.Split(':');
                if (parts.Length == 2)
                {
                    // Don't need to delete Qdrant collections when releasing kernels
                    // We'll keep them for reuse when the user comes back
                }
            }
        }
        else
        {
            // Remove only the specific kernel
            contextId ??= "default";
            string key = $"{userId}:{contextId}";
            this._userKernels.TryRemove(key, out _);
            
            // Don't need to delete Qdrant collections when releasing kernels
            // We'll keep them for reuse when the user comes back
        }

        await Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task ClearAllKernelsAsync()
    {
        this._userKernels.Clear();
        return Task.CompletedTask;
    }
    
    /// <summary>
    /// Delete Qdrant collections for a user.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">Optional context ID. If null, only deletes the default context collection.</param>
    /// <param name="deleteAllUserContexts">If true, deletes all collections for the user regardless of contextId.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task DeleteUserCollectionsAsync(string userId, string? contextId = null, bool deleteAllUserContexts = false)
    {
        if (deleteAllUserContexts)
        {
            // Get all collections and filter by userId
            var collections = await this._qdrantCollectionManager.ListCollectionsAsync();
            
            // Filter collections by user ID prefix
            var collectionPrefix = $"cc_{Models.Storage.QdrantCollectionName.NormalizeId(userId)}_";
            var userCollections = collections.Where(c => c.StartsWith(collectionPrefix));
            
            foreach (var collection in userCollections)
            {
                // Parse the collection name to extract contextId and type
                // Format: cc_{userId}_{contextId}_{type}
                if (Models.Storage.QdrantCollectionName.TryParse(collection, out var parsedName) && parsedName != null)
                {
                    await this._qdrantCollectionManager.DeleteCollectionAsync(userId, parsedName.ContextId, parsedName.Type);
                    this._logger.LogInformation("Deleted collection {CollectionName} for user {UserId}", collection, userId);
                }
                else
                {
                    this._logger.LogWarning("Failed to parse collection name: {CollectionName}", collection);
                }
            }
        }
        else
        {
            // Delete all collection types for the specific context
            contextId ??= "default";
            
            // Get all collections for this user
            var collections = await this._qdrantCollectionManager.ListCollectionsAsync();
            var collectionPrefix = $"cc_{Models.Storage.QdrantCollectionName.NormalizeId(userId)}_{Models.Storage.QdrantCollectionName.NormalizeId(contextId)}_";
            var contextCollections = collections.Where(c => c.StartsWith(collectionPrefix));
            
            foreach (var collection in contextCollections)
            {
                // Parse the collection name to extract the type
                if (Models.Storage.QdrantCollectionName.TryParse(collection, out var parsedName) && parsedName != null)
                {
                    await this._qdrantCollectionManager.DeleteCollectionAsync(userId, contextId, parsedName.Type);
                    this._logger.LogInformation("Deleted collection {CollectionName} for user {UserId} and context {ContextId}", collection, userId, contextId);
                }
                else
                {
                    this._logger.LogWarning("Failed to parse collection name: {CollectionName}", collection);
                }
            }
        }
    }

    /// <summary>
    /// Create a new user kernel info.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">The context ID.</param>
    /// <returns>A new user kernel info.</returns>
    private async Task<UserKernelInfo> CreateUserKernelInfoAsync(string userId, string contextId, string? contextName = null)
    {
        // First, ensure Qdrant collection exists for this user-context pair
        bool collectionCreated = await this._qdrantCollectionManager.EnsureCollectionExistsAsync(userId, contextId);
        if (!collectionCreated)
        {
            this._logger.LogWarning("Failed to create Qdrant collection for user {UserId} with context {ContextId}", userId, contextId);
            // Continue anyway, as the kernel might still work with fallback storage
        }

        // Get user configuration or create default
        var userConfig = await this._configRepository.GetConfigAsync(userId, contextId);

        // If no user config exists, create a default one with a context-specific system description
        if (userConfig == null)
        {
            userConfig = await this.CreateDefaultUserConfigAsync(userId, contextId, contextName);
        }
        
        // Create a kernel for the user
        Kernel kernel;
        this._logger.LogInformation("Creating kernel for user {UserId} with context {ContextId} using configuration", userId, contextId);
        kernel = this._semanticKernelProvider.GetCompletionKernel(userConfig);
        
        try 
        {
            // Register standard plugins - using the chat plugin
            // Using direct registration method instead of requiring the delegate
            SemanticKernelExtensions.RegisterChatPlugin(kernel, this._serviceProvider);
            
            // Also register the time plugin
            kernel.ImportPluginFromObject(new Microsoft.SemanticKernel.Plugins.Core.TimePlugin(), nameof(Microsoft.SemanticKernel.Plugins.Core.TimePlugin));
            
            // Register any custom kernel setup
            this._serviceProvider.GetService<SemanticKernelExtensions.KernelSetupHook>()?.Invoke(this._serviceProvider, kernel);
        }
        catch (Exception ex) 
        {
            this._logger.LogError(ex, "Error registering plugins for user {UserId} with context {ContextId}", userId, contextId);
        }
        
        // Apply any user-specific configuration
        if (userConfig != null)
        {
            this.ApplyUserConfigToKernel(kernel, userConfig);
        }
        
        return new UserKernelInfo(userId, contextId, kernel);
    }

    /// <summary>
    /// Create a default user configuration with context-specific system description.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">The context ID.</param>
    /// <param name="contextName">Optional human-readable context name (e.g., YouTube channel name).</param>
    /// <returns>A default user kernel configuration.</returns>
    private async Task<UserKernelConfig> CreateDefaultUserConfigAsync(string userId, string contextId, string? contextName = null)
    {
        var config = new UserKernelConfig
        {
            Id = Guid.NewGuid().ToString(),
            UserId = userId,
            ContextId = contextId,
            ContextName = contextName,
            SystemDescription = this.GenerateDefaultSystemDescription(contextId, contextName)
        };

        // Save the default config for future use
        await this._configRepository.SaveConfigAsync(config);
        
        this._logger.LogInformation("Created default configuration for user {UserId} with context {ContextId}", userId, contextId);
        
        return config;
    }

    /// <summary>
    /// Generate a default system description based on the context.
    /// </summary>
    /// <param name="contextId">The context ID.</param>
    /// <param name="contextName">Optional human-readable context name (e.g., YouTube channel name).</param>
    /// <returns>A context-specific system description.</returns>
    private string GenerateDefaultSystemDescription(string contextId, string? contextName = null)
    {
        if (contextId == "default")
        {
            return "This is a chat between an intelligent AI bot named Copilot and one or more participants. SK stands for Semantic Kernel, the AI platform used to build the bot. The AI was trained on data through 2021 and is not aware of events that have occurred since then. It also has no ability to access data on the Internet, so it should not claim that it can or say that it will go and look things up. Try to be concise with your answers, though it is not required. Knowledge cutoff: {{$knowledgeCutoff}} / Current date: {{TimePlugin.Now}}.";
        }

        // Use contextName if provided, otherwise fall back to contextId
        var displayName = !string.IsNullOrEmpty(contextName) ? contextName : contextId;

        // For channel-specific contexts, create a more specific description
        return $"This is a specialized AI assistant for the '{displayName}' YouTube channel. I have access to transcripts, video content, and information specific to this channel. I can answer questions about the videos, topics discussed, and insights from the channel content. When asked about my name or identity, I should identify as the AI assistant for the '{displayName}' channel. My knowledge is based on the video transcripts and metadata for this specific channel. Knowledge cutoff: {{{{$knowledgeCutoff}}}} / Current date: {{{{TimePlugin.Now}}}}.";
    }

    /// <summary>
    /// Apply user configuration to a kernel.
    /// </summary>
    /// <param name="kernel">The kernel to configure.</param>
    /// <param name="config">The user configuration.</param>
    private void ApplyUserConfigToKernel(Kernel kernel, UserKernelConfig config)
    {
        // Apply any additional user configuration that cannot be applied during kernel creation
        
        // Example: Selectively enable plugins based on user preferences
        if (config.EnabledPlugins.Count > 0)
        {
            this._logger.LogInformation("Applying user-specific plugin configuration for user {UserId} with context {ContextId}", 
                config.UserId, config.ContextId);
            
            // Register user-specific plugins here based on config.EnabledPlugins
        }
        
        // Apply any context-specific settings
        if (config.ContextSettings.Count > 0)
        {
            this._logger.LogInformation("Applying context-specific settings for user {UserId} with context {ContextId}", 
                config.UserId, config.ContextId);
            
            // Apply context-specific settings (e.g., for a YouTube channel)
        }
    }
}