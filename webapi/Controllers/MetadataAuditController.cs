// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json;
using CopilotChat.WebApi.Models.Response;
using CopilotChat.WebApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace CopilotChat.WebApi.Controllers;

/// <summary>
/// Admin controller for the GET /api/admin/metadata-audit endpoint (META-01).
///
/// Enumerates ALL Qdrant collections, samples up to <c>sampleSize</c> points from each,
/// and returns aggregated + per-collection field coverage as JSON — giving the developer
/// an authoritative, prod-accurate report of which payload fields are present, absent,
/// or partially populated across sampled chunks.
///
/// Auth: no explicit [Authorize] attribute — relies on the global
/// <c>MapControllers().RequireAuthorization()</c> in Program.cs, which the PassThrough
/// handler satisfies on Vultr. Mirrors KernelController pattern.
///
/// Security note (T-19-05): this endpoint intentionally crosses per-user collection
/// isolation to audit all collections. It is a developer tool for a single-tenant Vultr
/// environment; it MUST be access-restricted before any multi-tenant deployment.
/// </summary>
[ApiController]
[Route("api/admin")]
public class MetadataAuditController : ControllerBase
{
    private readonly IQdrantCollectionManager _qdrantCollectionManager;
    private readonly ILogger<MetadataAuditController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataAuditController"/> class.
    /// </summary>
    /// <param name="qdrantCollectionManager">The Qdrant collection manager (injected).</param>
    /// <param name="logger">The logger.</param>
    public MetadataAuditController(
        IQdrantCollectionManager qdrantCollectionManager,
        ILogger<MetadataAuditController> logger)
    {
        this._qdrantCollectionManager = qdrantCollectionManager;
        this._logger = logger;
    }

    /// <summary>
    /// Returns a JSON field-coverage report for all Qdrant collections.
    ///
    /// For each collection, scrolls up to <paramref name="sampleSize"/> points and checks
    /// presence of: video_title (OR content_title fallback), channel_name, upload_date,
    /// timestamp_position (via start_time), and chunk_text (via __text/text).
    ///
    /// Absent fields are explicitly reported as 0% — that absence is the diagnostic
    /// deliverable feeding Phase 20 ingest enrichment.
    ///
    /// sampleSize is validated to [1..200] per V5 input validation (T-19-04/Pitfall 4).
    /// The response includes raw_payload_keys from the first sampled point to resolve
    /// the KernelMemory chunk-text payload key (Assumption A1).
    /// </summary>
    /// <param name="sampleSize">
    /// Maximum points to sample per collection. Default 50, max 200.
    /// Out-of-range values are clamped (0 or negative → 50; &gt;200 → 200).
    /// </param>
    /// <returns>
    /// 200 OK with <see cref="MetadataAuditResponse"/> containing sampleSize,
    /// aggregated coverage, per-collection breakdown, and raw_payload_keys sample.
    /// </returns>
    [HttpGet("metadata-audit")]
    [ProducesResponseType(typeof(MetadataAuditResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMetadataAuditAsync([FromQuery] int sampleSize = 0)
    {
        // V5: validate and clamp sampleSize (T-19-04)
        var validatedSampleSize = MetadataAuditAggregator.ValidateSampleSize(sampleSize);

        this._logger.LogInformation(
            "MetadataAudit requested with sampleSize={RequestedSampleSize} → validated={ValidatedSampleSize}",
            sampleSize, validatedSampleSize);

        try
        {
            var collections = (await this._qdrantCollectionManager.ListCollectionsAsync()).ToList();

            this._logger.LogInformation("MetadataAudit: found {CollectionCount} collections", collections.Count);

            var allPayloads = new List<Dictionary<string, JsonElement>>();
            var collectionEntries = new List<CollectionCoverageEntry>();
            var rawPayloadKeys = new List<string>();

            foreach (var collectionName in collections)
            {
                var payloads = await this._qdrantCollectionManager.ScrollPointsAsync(collectionName, validatedSampleSize);

                // Capture the discoverable field names from the first non-empty point (resolves A1).
                // Use the flattened view so the report lists the ACTUAL candidate fields
                // (nested payload properties + parsed tag keys), not just the opaque
                // top-level {id, payload, tags} wrapper keys.
                if (rawPayloadKeys.Count == 0 && payloads.Count > 0)
                {
                    rawPayloadKeys = MetadataAuditAggregator.FlattenPayload(payloads[0])
                        .Keys.OrderBy(k => k).ToList();
                }

                var coverage = MetadataAuditAggregator.BuildCoverage(payloads);

                collectionEntries.Add(new CollectionCoverageEntry
                {
                    CollectionName = collectionName,
                    PointsSampled = payloads.Count,
                    FieldCoverage = coverage.FieldCoverage,
                });

                allPayloads.AddRange(payloads);
            }

            // Build aggregated coverage across all sampled points
            var aggregatedCoverage = MetadataAuditAggregator.BuildCoverage(allPayloads);

            this._logger.LogInformation(
                "MetadataAudit complete: {TotalPoints} points sampled across {CollectionCount} collections",
                allPayloads.Count, collections.Count);

            var response = new MetadataAuditResponse
            {
                SampleSize = validatedSampleSize,
                Aggregated = aggregatedCoverage.FieldCoverage,
                Collections = collectionEntries,
                RawPayloadKeys = rawPayloadKeys,
            };

            return this.Ok(response);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error running metadata audit");
            return this.StatusCode(StatusCodes.Status500InternalServerError,
                new { error = "Failed to run metadata audit", detail = ex.Message });
        }
    }
}
