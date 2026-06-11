// Copyright (c) Microsoft. All rights reserved.

using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CopilotChat.WebApi.Models.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.KernelMemory;

namespace CopilotChat.WebApi.Services;

/// <summary>
/// Manages Qdrant vector database collections for user-specific kernels.
/// Each user-context combination gets its own isolated collection in Qdrant.
/// </summary>
public class QdrantCollectionManager : IQdrantCollectionManager
{
    private readonly ILogger<QdrantCollectionManager> _logger;
    private readonly string _qdrantEndpoint;
    private readonly string? _qdrantApiKey;
    private readonly HttpClient _httpClient;
    private readonly int _vectorSize = 1536; // Fixed dimension for OpenAI text-embedding-ada-002 model

    /// <summary>
    /// Initializes a new instance of the QdrantCollectionManager class.
    /// </summary>
    /// <param name="configuration">Application configuration</param>
    /// <param name="httpClientFactory">HTTP client factory</param>
    /// <param name="logger">Logger</param>
    public QdrantCollectionManager(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<QdrantCollectionManager> logger)
    {
        this._logger = logger;
        this._httpClient = httpClientFactory.CreateClient();

        // Get Qdrant configuration from settings
        var qdrantConfig = configuration.GetSection("KernelMemory:Services:Qdrant");
        this._qdrantEndpoint = qdrantConfig["Endpoint"] ?? "http://localhost:6333";
        this._qdrantApiKey = qdrantConfig["APIKey"];

        // NOTE: We use a fixed vector size for OpenAI text-embedding-ada-002 model
        // Do NOT use EmbeddingModelMaxTokenTotal as that refers to the token limit, not the vector dimension

        this._logger.LogInformation("QdrantCollectionManager initialized with endpoint: {Endpoint}", this._qdrantEndpoint);
    }

    /// <summary>
    /// Get the collection name object for a specific user and context.
    /// </summary>
    /// <param name="userId">The user ID</param>
    /// <param name="contextId">The context ID</param>
    /// <param name="type">Optional type of collection (chat, document, etc.)</param>
    /// <returns>A QdrantCollectionName object</returns>
    public QdrantCollectionName GetCollectionName(string userId, string contextId, string type = "default")
    {
        return new QdrantCollectionName(userId, contextId, type);
    }

    /// <summary>
    /// Get the collection name string for a specific user and context.
    /// </summary>
    /// <param name="userId">The user ID</param>
    /// <param name="contextId">The context ID</param>
    /// <param name="type">Optional type of collection (chat, document, etc.)</param>
    /// <returns>A string representation of the collection name</returns>
    public string GetCollectionNameString(string userId, string contextId, string type = "default")
    {
        return this.GetCollectionName(userId, contextId, type).ToString();
    }

    /// <summary>
    /// Ensure a collection exists for the given user and context.
    /// Creates the collection if it doesn't already exist.
    /// </summary>
    /// <param name="userId">The user ID</param>
    /// <param name="contextId">The context ID</param>
    /// <param name="type">Optional type of collection (chat, document, etc.)</param>
    /// <returns>True if the collection was created or already exists</returns>
    public async Task<bool> EnsureCollectionExistsAsync(string userId, string contextId, string type = "default")
    {
        QdrantCollectionName collectionName = this.GetCollectionName(userId, contextId, type);
        string collectionNameString = collectionName.ToString();

        try
        {
            // Check if collection exists
            if (await this.CollectionExistsAsync(collectionNameString))
            {
                this._logger.LogInformation("Collection {CollectionName} already exists", collectionNameString);
                return true;
            }

            // Create the collection
            bool created = await this.CreateCollectionAsync(collectionNameString);
            if (created)
            {
                this._logger.LogInformation("Created new collection {CollectionName} for user {UserId} with context {ContextId} and type {Type}",
                    collectionNameString, userId, contextId, type);
                return true;
            }

            this._logger.LogError("Failed to create collection {CollectionName}", collectionNameString);
            return false;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error ensuring collection exists for {CollectionName}", collectionNameString);
            return false;
        }
    }

    /// <summary>
    /// Delete a collection for the given user and context.
    /// </summary>
    /// <param name="userId">The user ID</param>
    /// <param name="contextId">The context ID</param>
    /// <param name="type">Optional type of collection (chat, document, etc.)</param>
    /// <returns>True if the collection was deleted or didn't exist</returns>
    public async Task<bool> DeleteCollectionAsync(string userId, string contextId, string type = "default")
    {
        QdrantCollectionName collectionName = this.GetCollectionName(userId, contextId, type);
        string collectionNameString = collectionName.ToString();

        try
        {
            // Check if collection exists
            if (!await this.CollectionExistsAsync(collectionNameString))
            {
                this._logger.LogInformation("Collection {CollectionName} does not exist, nothing to delete", collectionNameString);
                return true;
            }

            // Delete the collection
            var request = new HttpRequestMessage(HttpMethod.Delete, $"{this._qdrantEndpoint}/collections/{collectionNameString}");
            if (!string.IsNullOrEmpty(this._qdrantApiKey))
            {
                request.Headers.Add("api-key", this._qdrantApiKey);
            }

            var response = await this._httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                this._logger.LogInformation("Deleted collection {CollectionName}", collectionNameString);
                return true;
            }

            this._logger.LogError("Failed to delete collection {CollectionName}: {StatusCode}",
                collectionNameString, response.StatusCode);
            return false;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error deleting collection {CollectionName}", collectionNameString);
            return false;
        }
    }

    /// <summary>
    /// Scroll (sample) up to <paramref name="sampleSize"/> points from the specified Qdrant collection,
    /// returning each point's payload as a dictionary of raw payload key-value pairs.
    /// Reuses <c>_httpClient</c>, <c>_qdrantEndpoint</c>, and <c>_qdrantApiKey</c> — no new
    /// <c>HttpClient</c> is constructed.
    /// </summary>
    /// <param name="collectionName">The Qdrant collection name to scroll.</param>
    /// <param name="sampleSize">Maximum number of points to retrieve. Must be in the range 1..200.</param>
    /// <returns>
    /// A list of payload dictionaries (one per sampled point).
    /// Returns an empty list if the collection is empty or the scroll request fails.
    /// </returns>
    public async Task<List<Dictionary<string, JsonElement>>> ScrollPointsAsync(string collectionName, int sampleSize)
    {
        try
        {
            var scrollBody = JsonSerializer.Serialize(new
            {
                limit = sampleSize,
                with_payload = true,
                with_vector = false
            });

            var request = new HttpRequestMessage(HttpMethod.Post,
                $"{this._qdrantEndpoint}/collections/{collectionName}/points/scroll");
            request.Content = new StringContent(scrollBody, Encoding.UTF8, "application/json");

            if (!string.IsNullOrEmpty(this._qdrantApiKey))
            {
                request.Headers.Add("api-key", this._qdrantApiKey);
            }

            var response = await this._httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                this._logger.LogWarning("Failed to scroll collection {CollectionName}: {StatusCode}",
                    collectionName, response.StatusCode);
                return new List<Dictionary<string, JsonElement>>();
            }

            var content = await response.Content.ReadAsStringAsync();
            var scrollResult = JsonSerializer.Deserialize<QdrantScrollResponse>(content);

            if (scrollResult?.Result?.Points == null)
            {
                return new List<Dictionary<string, JsonElement>>();
            }

            var payloads = new List<Dictionary<string, JsonElement>>();
            foreach (var point in scrollResult.Result.Points)
            {
                if (point.Payload != null)
                {
                    payloads.Add(point.Payload);
                }
            }

            return payloads;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error scrolling collection {CollectionName}", collectionName);
            return new List<Dictionary<string, JsonElement>>();
        }
    }

    /// <summary>
    /// List all collections.
    /// </summary>
    /// <returns>A list of collection names</returns>
    public async Task<IEnumerable<string>> ListCollectionsAsync()
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"{this._qdrantEndpoint}/collections");
            if (!string.IsNullOrEmpty(this._qdrantApiKey))
            {
                request.Headers.Add("api-key", this._qdrantApiKey);
            }

            var response = await this._httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<QdrantCollectionsResponse>(content);

                if (result != null && result.Result != null && result.Result.Collections != null)
                {
                    return result.Result.Collections.Select(c => c.Name);
                }
            }

            this._logger.LogError("Failed to list collections: {StatusCode}", response.StatusCode);
            return Enumerable.Empty<string>();
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error listing collections");
            return Enumerable.Empty<string>();
        }
    }

    /// <summary>
    /// Check if a collection exists.
    /// </summary>
    private async Task<bool> CollectionExistsAsync(string collectionName)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"{this._qdrantEndpoint}/collections/{collectionName}");
            if (!string.IsNullOrEmpty(this._qdrantApiKey))
            {
                request.Headers.Add("api-key", this._qdrantApiKey);
            }

            var response = await this._httpClient.SendAsync(request);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error checking if collection {CollectionName} exists", collectionName);
            return false;
        }
    }

    /// <summary>
    /// Create a new collection.
    /// </summary>
    private async Task<bool> CreateCollectionAsync(string collectionName)
    {
        try
        {
            var createRequest = new CreateCollectionRequest
            {
                Vectors = new CollectionVectorParams
                {
                    Size = this._vectorSize,
                    Distance = "Cosine"
                }
            };

            var json = JsonSerializer.Serialize(createRequest);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var request = new HttpRequestMessage(HttpMethod.Put, $"{this._qdrantEndpoint}/collections/{collectionName}");
            request.Content = content;

            if (!string.IsNullOrEmpty(this._qdrantApiKey))
            {
                request.Headers.Add("api-key", this._qdrantApiKey);
            }

            var response = await this._httpClient.SendAsync(request);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error creating collection {CollectionName}", collectionName);
            return false;
        }
    }

    // Removed NormalizeId method since it's now in QdrantCollectionName class

    #region Qdrant API Models

    private class QdrantCollectionsResponse
    {
        // Qdrant returns lowercase JSON keys ("result"/"collections"/"name"); System.Text.Json
        // is case-sensitive by default, so these attributes are required for binding (without
        // them Result stays null and the audit silently reports 0 collections). Status/Time are
        // intentionally left unmapped — they are unused and Qdrant types them (string "ok",
        // numeric time) incompatibly with these property types, which would throw if bound.
        [JsonPropertyName("result")]
        public CollectionsResult? Result { get; set; }
    }

    private class CollectionsResult
    {
        [JsonPropertyName("collections")]
        public List<CollectionInfo>? Collections { get; set; }
    }

    private class CollectionInfo
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }

    private class QdrantScrollResponse
    {
        [JsonPropertyName("result")]
        public ScrollResult? Result { get; set; }
    }

    private class ScrollResult
    {
        [JsonPropertyName("points")]
        public List<QdrantPoint>? Points { get; set; }
    }

    private class QdrantPoint
    {
        [JsonPropertyName("id")]
        public JsonElement Id { get; set; }

        [JsonPropertyName("payload")]
        public Dictionary<string, JsonElement>? Payload { get; set; }
    }

    private class CreateCollectionRequest
    {
        [JsonPropertyName("vectors")]
        public CollectionVectorParams Vectors { get; set; } = new CollectionVectorParams();
    }

    private class CollectionVectorParams
    {
        [JsonPropertyName("size")]
        public int Size { get; set; }

        [JsonPropertyName("distance")]
        public string Distance { get; set; } = "Cosine";
    }

    #endregion
}
