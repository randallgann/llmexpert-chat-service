// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace CopilotChat.WebApi.Services.KbStatsBackend;

// Response records for kb-stats endpoint JSON parsing
internal record KbStatsCountResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("data")] KbStatsCountData? Data
);

internal record KbStatsCountData(
    [property: JsonPropertyName("count")] int Count
);

internal record KbStatsTitleResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("data")] KbStatsTitleData? Data
);

internal record KbStatsTitleData(
    [property: JsonPropertyName("matches")] List<string>? Matches
);

internal record KbStatsRecencyResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("data")] KbStatsRecencyData? Data
);

internal record KbStatsRecencyData(
    [property: JsonPropertyName("items")] List<KbStatsRecencyItem>? Items
);

internal record KbStatsRecencyItem(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("date")] string Date
);

/// <summary>
/// HTTP-based implementation of IKbStatsBackend that calls the rag-widget
/// /api/internal/kb-stats endpoint. This is the active Postgres-backed backend (D-01, D-02).
/// </summary>
public sealed class PostgresKbStatsBackend : IKbStatsBackend, IDisposable
{
    private const string InternalServiceHeader = "X-Internal-Service";
    private const string InternalServiceName = "chat-copilot";

    private readonly HttpClient _httpClient;
    private readonly string _apiBaseUrl;
    private readonly ILogger<PostgresKbStatsBackend> _logger;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the PostgresKbStatsBackend.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="logger">The logger.</param>
    public PostgresKbStatsBackend(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<PostgresKbStatsBackend> logger)
    {
        this._httpClient = httpClientFactory.CreateClient("KbStatsClient");
        this._logger = logger;
        this._apiBaseUrl = configuration.GetValue<string>("RagWidget:ApiBaseUrl")
            ?? configuration.GetValue<string>("API_SERVICE_URL")
            ?? "http://localhost:3001";

        // Same internal-service auth header as UserApiKeyRetrievalService
        this._httpClient.DefaultRequestHeaders.Add(InternalServiceHeader, InternalServiceName);
    }

    /// <inheritdoc/>
    public async Task<int> GetVideoCountAsync(string userId, string contextId, CancellationToken ct = default)
    {
        var url = $"{this._apiBaseUrl}/api/internal/kb-stats" +
                  $"?userId={Uri.EscapeDataString(userId)}" +
                  $"&contextId={Uri.EscapeDataString(contextId)}" +
                  $"&query=count";
        try
        {
            var response = await this._httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                this._logger.LogWarning(
                    "KB stats count returned non-success status {Status} for user {UserId}",
                    response.StatusCode, userId);
                return -1;
            }
            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<KbStatsCountResponse>(json);
            return result?.Success == true ? (result.Data?.Count ?? -1) : -1;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error fetching kb-stats count for user {UserId} contextId {ContextId}", userId, contextId);
            return -1;
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> FindVideoByTitleAsync(string userId, string contextId, string titleQuery, CancellationToken ct = default)
    {
        var url = $"{this._apiBaseUrl}/api/internal/kb-stats" +
                  $"?userId={Uri.EscapeDataString(userId)}" +
                  $"&contextId={Uri.EscapeDataString(contextId)}" +
                  $"&query=title" +
                  $"&title={Uri.EscapeDataString(titleQuery)}";
        try
        {
            var response = await this._httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                this._logger.LogWarning(
                    "KB stats title search returned non-success status {Status} for user {UserId}",
                    response.StatusCode, userId);
                return Array.Empty<string>();
            }
            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<KbStatsTitleResponse>(json);
            return result?.Success == true
                ? (IReadOnlyList<string>)(result.Data?.Matches ?? new List<string>())
                : Array.Empty<string>();
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error fetching kb-stats title search for user {UserId} contextId {ContextId} title {Title}", userId, contextId, titleQuery);
            return Array.Empty<string>();
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<(string Title, DateTimeOffset Date)>> GetRecentVideosAsync(string userId, string contextId, string recencyType, int limit = 3, CancellationToken ct = default)
    {
        var url = $"{this._apiBaseUrl}/api/internal/kb-stats" +
                  $"?userId={Uri.EscapeDataString(userId)}" +
                  $"&contextId={Uri.EscapeDataString(contextId)}" +
                  $"&query=recency" +
                  $"&recencyType={Uri.EscapeDataString(recencyType)}" +
                  $"&limit={limit}";
        try
        {
            var response = await this._httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                this._logger.LogWarning(
                    "KB stats recency returned non-success status {Status} for user {UserId}",
                    response.StatusCode, userId);
                return Array.Empty<(string, DateTimeOffset)>();
            }
            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<KbStatsRecencyResponse>(json);
            if (result?.Success != true || result.Data?.Items == null)
            {
                return Array.Empty<(string, DateTimeOffset)>();
            }
            var items = result.Data.Items
                .Where(i => !string.IsNullOrEmpty(i.Title))
                .Select(i => (
                    i.Title,
                    DateTimeOffset.TryParse(i.Date, out var d) ? d : DateTimeOffset.MinValue
                ))
                .ToList();
            return items;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error fetching kb-stats recency for user {UserId} contextId {ContextId}", userId, contextId);
            return Array.Empty<(string, DateTimeOffset)>();
        }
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
