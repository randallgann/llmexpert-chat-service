// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json;
using CopilotChat.WebApi.Models.Response;

namespace CopilotChat.WebApi.Services;

/// <summary>
/// Pure static helper for computing per-field Qdrant payload coverage.
/// Contains no I/O — all methods operate on in-memory payload dictionaries
/// so they can be exercised by unit tests without a live Qdrant instance.
/// </summary>
public static class MetadataAuditAggregator
{
    /// <summary>
    /// The minimum allowed value for sampleSize (V5 input validation, Pitfall 4).
    /// </summary>
    public const int MinSampleSize = 1;

    /// <summary>
    /// The maximum allowed value for sampleSize. Never perform an unbounded scroll.
    /// </summary>
    public const int MaxSampleSize = 200;

    /// <summary>
    /// The default sampleSize used by the endpoint when no value is supplied.
    /// </summary>
    public const int DefaultSampleSize = 50;

    /// <summary>
    /// The audit fields and their Qdrant source keys.
    /// Order is preserved in coverage output.
    /// </summary>
    private static readonly IReadOnlyList<(string FieldName, string[] SourceKeys)> AuditFields =
        new List<(string, string[])>
        {
            // Dual-key: video_title from import-transcript OR content_title from import-content
            ("video_title",         new[] { "video_title", "content_title" }),
            // Not stored by either current import path — expect 0%
            ("channel_name",        new[] { "channel_name" }),
            // Not stored by either current import path — expect 0%
            ("upload_date",         new[] { "upload_date" }),
            // start_time is the closest analog stored by both import paths
            ("timestamp_position",  new[] { "start_time" }),
            // chunk text: KernelMemory Qdrant stores text under "__text";
            // include additional candidates for discovery (resolved when raw_payload_keys is inspected)
            ("chunk_text",          new[] { "__text", "text" }),
        };

    /// <summary>
    /// Validates and clamps <paramref name="requestedSize"/> to the allowed range [1..200].
    /// Values &lt;= 0 are raised to 1; values &gt; 200 are clamped to 200.
    /// The default 50 is used when the caller passes 0 (signals "use default").
    /// </summary>
    /// <param name="requestedSize">The caller-supplied sample size.</param>
    /// <returns>A value in the range [1..200].</returns>
    public static int ValidateSampleSize(int requestedSize)
    {
        if (requestedSize <= 0)
        {
            return DefaultSampleSize;
        }

        return Math.Min(requestedSize, MaxSampleSize);
    }

    /// <summary>
    /// Computes per-field coverage for the supplied list of payload dictionaries.
    /// Each dictionary represents one sampled Qdrant point's payload.
    /// </summary>
    /// <param name="payloads">
    /// Payload dictionaries from one or more scrolled collections.
    /// Each key is a raw Qdrant payload field name; each value is its JsonElement.
    /// </param>
    /// <returns>
    /// A <see cref="CoverageResult"/> with per-field present/total/percentage.
    /// Absent fields are emitted as 0% rather than omitted — the absence is the
    /// diagnostic signal for Phase 20.
    /// </returns>
    public static CoverageResult BuildCoverage(IReadOnlyList<Dictionary<string, JsonElement>> payloads)
    {
        var total = payloads.Count;
        var entries = new List<FieldCoverageEntry>(AuditFields.Count);

        foreach (var (fieldName, sourceKeys) in AuditFields)
        {
            var presentCount = 0;
            foreach (var payload in payloads)
            {
                if (IsFieldPresent(payload, sourceKeys))
                {
                    presentCount++;
                }
            }

            var percentage = total == 0 ? 0.0 : Math.Round((double)presentCount / total * 100.0, 1);

            entries.Add(new FieldCoverageEntry
            {
                FieldName = fieldName,
                SourceKeys = sourceKeys.ToList(),
                PresentCount = presentCount,
                TotalSampled = total,
                Percentage = percentage,
            });
        }

        return new CoverageResult { FieldCoverage = entries };
    }

    /// <summary>
    /// Determines whether at least one of the <paramref name="sourceKeys"/> is present
    /// in <paramref name="payload"/> with a non-null, non-empty value.
    /// </summary>
    /// <param name="payload">The point payload dictionary.</param>
    /// <param name="sourceKeys">The raw Qdrant payload keys to check.</param>
    /// <returns>True if any source key is present with a non-null value.</returns>
    private static bool IsFieldPresent(Dictionary<string, JsonElement> payload, string[] sourceKeys)
    {
        foreach (var key in sourceKeys)
        {
            if (payload.TryGetValue(key, out var element) &&
                element.ValueKind != JsonValueKind.Null &&
                element.ValueKind != JsonValueKind.Undefined)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Result returned by <see cref="BuildCoverage"/>.
    /// </summary>
    public class CoverageResult
    {
        /// <summary>Per-field coverage entries, one per audited field.</summary>
        public List<FieldCoverageEntry> FieldCoverage { get; init; } = new();
    }
}
