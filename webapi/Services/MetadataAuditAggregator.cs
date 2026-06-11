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
            // chunk text: KernelMemory nests the chunk under the "payload" key as a JSON
            // string whose "text" property holds the content (resolved via Vultr UAT —
            // A1). FlattenPayload surfaces that nested "text" so this key now resolves.
            ("chunk_text",          new[] { "text", "__text" }),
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

        // Normalize each raw point payload into a flat candidate-field view before matching.
        // KernelMemory stores a nested shape — top-level {id, payload, tags} where the chunk
        // text lives in the "payload" JSON string and metadata lives in "tags" — so a flat
        // top-level lookup would miss everything. FlattenPayload is a no-op for already-flat
        // dictionaries, so synthetic/unit-test payloads keep working unchanged.
        var flattened = new List<Dictionary<string, JsonElement>>(total);
        foreach (var payload in payloads)
        {
            flattened.Add(FlattenPayload(payload));
        }

        var entries = new List<FieldCoverageEntry>(AuditFields.Count);

        foreach (var (fieldName, sourceKeys) in AuditFields)
        {
            var presentCount = 0;
            foreach (var payload in flattened)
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
    /// Flattens a raw KernelMemory Qdrant point payload into a single-level dictionary of
    /// candidate fields so the flat coverage check can find values that actually live nested.
    ///
    /// KernelMemory points have top-level keys <c>id</c>, <c>payload</c>, and <c>tags</c>:
    /// <list type="bullet">
    /// <item><c>payload</c> is a JSON <em>string</em> like
    /// <c>{"text":"…","file":"…","last_update":"…"}</c> — its properties (notably
    /// <c>text</c>) are merged in.</item>
    /// <item><c>tags</c> is an array of <c>"key:value"</c> strings (e.g.
    /// <c>"chatid:…"</c>, and any future <c>"channel_name:…"</c>) — each is split into a
    /// key→value entry.</item>
    /// </list>
    /// Top-level keys win on collision; the nested payload wins over tags. Already-flat
    /// dictionaries (no <c>payload</c>/<c>tags</c>) pass through unchanged, so unit-test
    /// payloads and any future top-level fields keep working.
    /// </summary>
    /// <param name="raw">The raw point payload returned by the Qdrant scroll.</param>
    /// <returns>A flattened dictionary of candidate field names to values.</returns>
    public static Dictionary<string, JsonElement> FlattenPayload(Dictionary<string, JsonElement> raw)
    {
        var flat = new Dictionary<string, JsonElement>(raw.Count, StringComparer.Ordinal);

        // 1. Top-level keys first — these take precedence on any collision.
        foreach (var kvp in raw)
        {
            flat[kvp.Key] = kvp.Value;
        }

        // 2. Nested content payload: raw["payload"] is a JSON string holding the chunk
        //    text and ingest-time fields. Merge its properties without clobbering top-level.
        if (raw.TryGetValue("payload", out var nested) && nested.ValueKind == JsonValueKind.String)
        {
            var nestedJson = nested.GetString();
            if (!string.IsNullOrWhiteSpace(nestedJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(nestedJson);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in doc.RootElement.EnumerateObject())
                        {
                            if (!flat.ContainsKey(prop.Name))
                            {
                                flat[prop.Name] = prop.Value.Clone();
                            }
                        }
                    }
                }
                catch (JsonException)
                {
                    // Nested payload was not JSON — leave the raw string key in place.
                }
            }
        }

        // 3. KernelMemory tags: array of "key:value" strings. Expose each so tag-stored
        //    metadata (present and future) is detectable. First occurrence of a key wins.
        if (raw.TryGetValue("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
        {
            foreach (var tag in tags.EnumerateArray())
            {
                if (tag.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var entry = tag.GetString();
                if (string.IsNullOrEmpty(entry))
                {
                    continue;
                }

                var sep = entry.IndexOf(':');
                if (sep <= 0)
                {
                    continue;
                }

                var key = entry.Substring(0, sep);
                if (!flat.ContainsKey(key))
                {
                    flat[key] = JsonSerializer.SerializeToElement(entry.Substring(sep + 1));
                }
            }
        }

        return flat;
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
