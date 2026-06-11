// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Models.Response;

/// <summary>
/// Response model for the GET /api/admin/metadata-audit endpoint.
/// Reports per-field payload coverage aggregated across all sampled Qdrant collections
/// plus a per-collection breakdown, enabling Phase 20 gap identification.
/// </summary>
public class MetadataAuditResponse
{
    /// <summary>
    /// The number of points sampled per collection (bounded to 1..200, default 50).
    /// </summary>
    public int SampleSize { get; set; }

    /// <summary>
    /// Coverage aggregated across all collections and all sampled points.
    /// Each entry reports present/total/percentage for one payload field.
    /// </summary>
    public List<FieldCoverageEntry> Aggregated { get; set; } = new();

    /// <summary>
    /// Per-collection breakdown. Each entry names one Qdrant collection
    /// and provides the same field coverage structure for points sampled from that collection only.
    /// </summary>
    public List<CollectionCoverageEntry> Collections { get; set; } = new();

    /// <summary>
    /// A sample of raw payload keys observed from the first non-empty point encountered
    /// during the audit. Used to discover the exact KernelMemory chunk-text payload key
    /// (resolves Assumption A1 from the research doc).
    /// Empty list when no points were sampled.
    /// </summary>
    public List<string> RawPayloadKeys { get; set; } = new();
}

/// <summary>
/// Coverage statistics for a single payload field, aggregated across a set of sampled points.
/// </summary>
public class FieldCoverageEntry
{
    /// <summary>
    /// The canonical audit field name (e.g., "video_title", "channel_name", "timestamp_position").
    /// </summary>
    public string FieldName { get; set; } = string.Empty;

    /// <summary>
    /// The raw Qdrant payload key(s) used to determine presence for this field.
    /// For video_title this is ["video_title", "content_title"] (dual-key check).
    /// For timestamp_position this is ["start_time"] (closest analog).
    /// </summary>
    public List<string> SourceKeys { get; set; } = new();

    /// <summary>
    /// Number of sampled points where at least one source key was present and non-null.
    /// </summary>
    public int PresentCount { get; set; }

    /// <summary>
    /// Total number of points sampled for this field.
    /// </summary>
    public int TotalSampled { get; set; }

    /// <summary>
    /// Percentage of sampled points where the field was present (0..100).
    /// Absent fields report 0.0, not null, so gaps are explicit.
    /// </summary>
    public double Percentage { get; set; }
}

/// <summary>
/// Coverage statistics for a single Qdrant collection.
/// </summary>
public class CollectionCoverageEntry
{
    /// <summary>
    /// The Qdrant collection name.
    /// </summary>
    public string CollectionName { get; set; } = string.Empty;

    /// <summary>
    /// Number of points sampled from this collection.
    /// </summary>
    public int PointsSampled { get; set; }

    /// <summary>
    /// Per-field coverage for points sampled from this collection.
    /// </summary>
    public List<FieldCoverageEntry> FieldCoverage { get; set; } = new();
}
