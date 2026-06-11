// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Services;

using CopilotChat.WebApi.Models.Storage;

/// <summary>
/// Interface for managing Qdrant vector database collections for user-specific kernels.
/// </summary>
public interface IQdrantCollectionManager
{
    /// <summary>
    /// Get the collection name object for a specific user and context.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">The context ID.</param>
    /// <param name="type">Optional type of collection (chat, document, etc.).</param>
    /// <returns>A QdrantCollectionName object.</returns>
    QdrantCollectionName GetCollectionName(string userId, string contextId, string type = "default");

    /// <summary>
    /// Get the collection name string for a specific user and context.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">The context ID.</param>
    /// <param name="type">Optional type of collection (chat, document, etc.).</param>
    /// <returns>A string representation of the collection name.</returns>
    string GetCollectionNameString(string userId, string contextId, string type = "default");

    /// <summary>
    /// Ensure a collection exists for the given user and context.
    /// Creates the collection if it doesn't already exist.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">The context ID.</param>
    /// <param name="type">Optional type of collection (chat, document, etc.).</param>
    /// <returns>True if the collection was created or already exists.</returns>
    Task<bool> EnsureCollectionExistsAsync(string userId, string contextId, string type = "default");

    /// <summary>
    /// Delete a collection for the given user and context.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="contextId">The context ID.</param>
    /// <param name="type">Optional type of collection (chat, document, etc.).</param>
    /// <returns>True if the collection was deleted or didn't exist.</returns>
    Task<bool> DeleteCollectionAsync(string userId, string contextId, string type = "default");

    /// <summary>
    /// List all collections.
    /// </summary>
    /// <returns>A list of collection names.</returns>
    Task<IEnumerable<string>> ListCollectionsAsync();

    /// <summary>
    /// Scroll (sample) up to <paramref name="sampleSize"/> points from the specified Qdrant collection,
    /// returning each point's payload as a dictionary of raw payload key-value pairs.
    /// Reuses the internal <c>HttpClient</c>, endpoint, and API key already wired by this manager —
    /// no new <c>HttpClient</c> is constructed.
    /// </summary>
    /// <param name="collectionName">The Qdrant collection name to scroll.</param>
    /// <param name="sampleSize">Maximum number of points to retrieve. Must be in the range 1..200.</param>
    /// <returns>
    /// A list of payload dictionaries (one per sampled point).
    /// Returns an empty list if the collection is empty or the scroll request fails.
    /// </returns>
    Task<List<Dictionary<string, System.Text.Json.JsonElement>>> ScrollPointsAsync(string collectionName, int sampleSize);
}
