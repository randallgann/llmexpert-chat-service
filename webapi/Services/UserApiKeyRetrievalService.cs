// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace CopilotChat.WebApi.Services;

/// <summary>
/// Response from the user API key retrieval endpoint.
/// </summary>
public record UserApiKeyResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("data")] UserApiKeyData? Data,
    [property: JsonPropertyName("error")] string? Error
);

/// <summary>
/// Data returned from the user API key retrieval endpoint.
/// </summary>
public record UserApiKeyData(
    [property: JsonPropertyName("apiKey")] string? ApiKey,
    [property: JsonPropertyName("provider")] string? Provider,
    [property: JsonPropertyName("validationStatus")] string? ValidationStatus
);

/// <summary>
/// Service for retrieving user API keys from the rag-widget API service.
/// </summary>
public interface IUserApiKeyRetrievalService
{
    /// <summary>
    /// Retrieves a decrypted API key for a specific user and provider.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="provider">The AI provider (openai, google, anthropic, xai).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The decrypted API key, or null if not found.</returns>
    Task<string?> GetUserApiKeyAsync(string userId, string provider, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks if a user has a valid API key for a specific provider.
    /// </summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="provider">The AI provider.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the user has a valid API key for the provider.</returns>
    Task<bool> HasValidApiKeyAsync(string userId, string provider, CancellationToken cancellationToken = default);
}

/// <summary>
/// Implementation of the user API key retrieval service.
/// </summary>
public sealed class UserApiKeyRetrievalService : IUserApiKeyRetrievalService, IDisposable
{
    private const string InternalServiceHeader = "X-Internal-Service";
    private const string InternalServiceName = "chat-copilot";

    private readonly HttpClient _httpClient;
    private readonly string _apiBaseUrl;
    private readonly ILogger<UserApiKeyRetrievalService> _logger;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the UserApiKeyRetrievalService.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="logger">The logger.</param>
    public UserApiKeyRetrievalService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<UserApiKeyRetrievalService> logger)
    {
        this._httpClient = httpClientFactory.CreateClient("UserApiKeyClient");
        this._logger = logger;

        // Get the API base URL from configuration
        // In Kubernetes, this would be the internal service URL
        this._apiBaseUrl = configuration.GetValue<string>("RagWidget:ApiBaseUrl")
            ?? configuration.GetValue<string>("API_SERVICE_URL")
            ?? "http://localhost:3001";

        // Set up default headers
        this._httpClient.DefaultRequestHeaders.Add(InternalServiceHeader, InternalServiceName);
    }

    /// <inheritdoc/>
    public async Task<string?> GetUserApiKeyAsync(string userId, string provider, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            this._logger.LogWarning("GetUserApiKeyAsync called with empty userId");
            return null;
        }

        if (string.IsNullOrWhiteSpace(provider))
        {
            this._logger.LogWarning("GetUserApiKeyAsync called with empty provider");
            return null;
        }

        var normalizedProvider = provider.ToLowerInvariant();
        var url = $"{this._apiBaseUrl}/api/user-keys/{normalizedProvider}/decrypted?userId={Uri.EscapeDataString(userId)}";

        this._logger.LogDebug("Retrieving API key for user {UserId} and provider {Provider}", userId, normalizedProvider);

        try
        {
            var response = await this._httpClient.GetAsync(url, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
                this._logger.LogWarning(
                    "Failed to retrieve API key for user {UserId} and provider {Provider}. Status: {StatusCode}, Error: {Error}",
                    userId, normalizedProvider, response.StatusCode, errorContent);
                return null;
            }

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var result = JsonSerializer.Deserialize<UserApiKeyResponse>(content);

            if (result == null || !result.Success || result.Data == null)
            {
                this._logger.LogDebug("No API key found for user {UserId} and provider {Provider}", userId, normalizedProvider);
                return null;
            }

            this._logger.LogDebug("Successfully retrieved API key for user {UserId} and provider {Provider}", userId, normalizedProvider);
            return result.Data.ApiKey;
        }
        catch (HttpRequestException ex)
        {
            this._logger.LogError(ex, "HTTP error retrieving API key for user {UserId} and provider {Provider}", userId, normalizedProvider);
            return null;
        }
        catch (JsonException ex)
        {
            this._logger.LogError(ex, "JSON parsing error retrieving API key for user {UserId} and provider {Provider}", userId, normalizedProvider);
            return null;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Unexpected error retrieving API key for user {UserId} and provider {Provider}", userId, normalizedProvider);
            return null;
        }
    }

    /// <inheritdoc/>
    public async Task<bool> HasValidApiKeyAsync(string userId, string provider, CancellationToken cancellationToken = default)
    {
        var apiKey = await this.GetUserApiKeyAsync(userId, provider, cancellationToken);
        return !string.IsNullOrEmpty(apiKey);
    }

    /// <summary>
    /// Disposes the HTTP client.
    /// </summary>
    public void Dispose()
    {
        if (!this._disposed)
        {
            this._httpClient.Dispose();
            this._disposed = true;
        }
    }
}
