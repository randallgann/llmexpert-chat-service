// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Services.KbStatsBackend;

/// <summary>
/// RESERVED stub implementation of IKbStatsBackend using Qdrant metadata (D-01).
/// This backend is NOT registered as the active IKbStatsBackend binding.
/// PostgresKbStatsBackend is the active implementation for Phase 20.
/// QdrantKbStatsBackend is reserved for future use (Phase 21+) if direct
/// Qdrant payload queries prove advantageous over Postgres for metadata queries.
/// </summary>
public sealed class QdrantKbStatsBackend : IKbStatsBackend
{
    private readonly ILogger<QdrantKbStatsBackend> _logger;

    /// <summary>
    /// Initializes a new instance of QdrantKbStatsBackend (reserved stub).
    /// </summary>
    /// <param name="logger">The logger.</param>
    public QdrantKbStatsBackend(ILogger<QdrantKbStatsBackend> logger)
    {
        this._logger = logger;
    }

    /// <inheritdoc/>
    /// <remarks>Reserved for future use (D-01). Not implemented.</remarks>
    public Task<int> GetVideoCountAsync(string userId, string contextId, CancellationToken ct = default)
    {
        this._logger.LogWarning(
            "QdrantKbStatsBackend.GetVideoCountAsync called — this backend is reserved for Phase 21+ (D-01). Returning -1.");
        return Task.FromResult(-1);
    }

    /// <inheritdoc/>
    /// <remarks>Reserved for future use (D-01). Not implemented.</remarks>
    public Task<IReadOnlyList<string>> FindVideoByTitleAsync(string userId, string contextId, string titleQuery, CancellationToken ct = default)
    {
        this._logger.LogWarning(
            "QdrantKbStatsBackend.FindVideoByTitleAsync called — this backend is reserved for Phase 21+ (D-01). Returning empty list.");
        return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }

    /// <inheritdoc/>
    /// <remarks>Reserved for future use (D-01). Not implemented.</remarks>
    public Task<IReadOnlyList<(string Title, DateTimeOffset Date)>> GetRecentVideosAsync(string userId, string contextId, string recencyType, int limit = 3, CancellationToken ct = default)
    {
        this._logger.LogWarning(
            "QdrantKbStatsBackend.GetRecentVideosAsync called — this backend is reserved for Phase 21+ (D-01). Returning empty list.");
        return Task.FromResult<IReadOnlyList<(string Title, DateTimeOffset Date)>>(Array.Empty<(string, DateTimeOffset)>());
    }
}
