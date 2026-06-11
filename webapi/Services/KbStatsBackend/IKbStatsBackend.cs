// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Services.KbStatsBackend;

/// <summary>
/// Abstraction over knowledge-base metadata backends.
/// Phase 20: PostgresKbStatsBackend is the active implementation (D-01).
/// QdrantKbStatsBackend is wired in but reserved for future use (D-01).
/// </summary>
public interface IKbStatsBackend
{
    /// <summary>Gets video/content count for the given user+context scope.</summary>
    /// <param name="userId">The user ID (tenant identifier).</param>
    /// <param name="contextId">The context ID (channel, folder slug, or widget identifier).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The count of videos/transcripts, or -1 on error.</returns>
    Task<int> GetVideoCountAsync(string userId, string contextId, CancellationToken ct = default);

    /// <summary>Returns matched titles (case-insensitive substring). Empty list = no match.</summary>
    /// <param name="userId">The user ID (tenant identifier).</param>
    /// <param name="contextId">The context ID (channel, folder slug, or widget identifier).</param>
    /// <param name="titleQuery">The title substring to search for.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>List of matched video titles, or empty list if none found.</returns>
    Task<IReadOnlyList<string>> FindVideoByTitleAsync(string userId, string contextId, string titleQuery, CancellationToken ct = default);

    /// <summary>Returns (Title, Date) pairs ordered by recencyType ("published" or "added").</summary>
    /// <param name="userId">The user ID (tenant identifier).</param>
    /// <param name="contextId">The context ID (channel, folder slug, or widget identifier).</param>
    /// <param name="recencyType">"published" for Video.publishedAt order; "added" for library createdAt order.</param>
    /// <param name="limit">Maximum number of results to return.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>List of (Title, Date) tuples, or empty list on error.</returns>
    Task<IReadOnlyList<(string Title, DateTimeOffset Date)>> GetRecentVideosAsync(string userId, string contextId, string recencyType, int limit = 3, CancellationToken ct = default);
}
