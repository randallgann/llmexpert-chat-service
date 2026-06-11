// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json;
using CopilotChat.WebApi.Services;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// Unit and integration tests for the metadata audit endpoint (META-01).
///
/// Unit tests (Coverage_* and SampleSize_*) use the pure <see cref="MetadataAuditAggregator"/>
/// helper with synthetic payload dictionaries — no live Qdrant required.
///
/// Integration test (Endpoint_Returns200WithStructure) requires a running Qdrant instance.
/// </summary>
public class MetadataAuditTests
{
    // ─── Helpers ─────────────────────────────────────────────────────────────────

    private static Dictionary<string, JsonElement> MakePayload(Dictionary<string, string?> fields)
    {
        // Serialize a string-valued dict to JsonElement values
        var doc = JsonDocument.Parse(JsonSerializer.Serialize(fields));
        var result = new Dictionary<string, JsonElement>();
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            result[prop.Name] = prop.Value.Clone();
        }
        return result;
    }

    // ─── Unit tests (pure aggregation, no network) ───────────────────────────────

    /// <summary>
    /// A payload that has content_title but no video_title counts video_title as PRESENT
    /// (dual-key presence check: video_title OR content_title).
    /// </summary>
    [Fact]
    public void Coverage_VideoTitle_CountsContentTitleFallback()
    {
        var payloads = new List<Dictionary<string, JsonElement>>
        {
            MakePayload(new Dictionary<string, string?> { ["content_title"] = "My Video" })
        };

        var result = MetadataAuditAggregator.BuildCoverage(payloads);

        var videoTitle = result.FieldCoverage.First(f => f.FieldName == "video_title");
        Assert.Equal(1, videoTitle.PresentCount);
        Assert.Equal(1, videoTitle.TotalSampled);
        Assert.Equal(100.0, videoTitle.Percentage, 1);
        Assert.Contains("content_title", videoTitle.SourceKeys);
    }

    /// <summary>
    /// Payloads lacking channel_name, upload_date, and timestamp_position report present=0
    /// and percentage=0 for each of those fields.
    /// </summary>
    [Fact]
    public void Coverage_AbsentFields_ReportZero()
    {
        var payloads = new List<Dictionary<string, JsonElement>>
        {
            MakePayload(new Dictionary<string, string?> { ["video_title"] = "A Title" }),
            MakePayload(new Dictionary<string, string?> { ["video_title"] = "B Title" })
        };

        var result = MetadataAuditAggregator.BuildCoverage(payloads);

        foreach (var absentField in new[] { "channel_name", "upload_date", "timestamp_position" })
        {
            var coverage = result.FieldCoverage.First(f => f.FieldName == absentField);
            Assert.Equal(0, coverage.PresentCount);
            Assert.Equal(2, coverage.TotalSampled);
            Assert.Equal(0.0, coverage.Percentage, 1);
        }
    }

    /// <summary>
    /// A payload with start_time counts as timestamp_position PRESENT (closest analog),
    /// and the response notes start_time as the source key.
    /// </summary>
    [Fact]
    public void Coverage_TimestampPosition_UsesStartTime()
    {
        var payloads = new List<Dictionary<string, JsonElement>>
        {
            MakePayload(new Dictionary<string, string?> { ["start_time"] = "42.5" })
        };

        var result = MetadataAuditAggregator.BuildCoverage(payloads);

        var tsPos = result.FieldCoverage.First(f => f.FieldName == "timestamp_position");
        Assert.Equal(1, tsPos.PresentCount);
        Assert.Equal(1, tsPos.TotalSampled);
        Assert.Equal(100.0, tsPos.Percentage, 1);
        Assert.Contains("start_time", tsPos.SourceKeys);
    }

    /// <summary>
    /// Aggregated counts equal the sum of per-collection counts; sampleSize is echoed correctly.
    /// </summary>
    [Fact]
    public void Coverage_Aggregation_SumsAcrossCollections()
    {
        var collectionA = new List<Dictionary<string, JsonElement>>
        {
            MakePayload(new Dictionary<string, string?> { ["video_title"] = "Title A1" }),
            MakePayload(new Dictionary<string, string?> { ["video_title"] = "Title A2" })
        };

        var collectionB = new List<Dictionary<string, JsonElement>>
        {
            MakePayload(new Dictionary<string, string?> { ["content_title"] = "Title B1" }),
            MakePayload(new Dictionary<string, string?> { ["video_id"] = "vid-123" }) // no title
        };

        // Aggregate both collections
        var allPayloads = collectionA.Concat(collectionB).ToList();
        var combined = MetadataAuditAggregator.BuildCoverage(allPayloads);

        var videoTitleCombined = combined.FieldCoverage.First(f => f.FieldName == "video_title");
        Assert.Equal(4, videoTitleCombined.TotalSampled);

        // collectionA: 2 present (video_title), collectionB: 1 present (content_title fallback), 1 absent
        Assert.Equal(3, videoTitleCombined.PresentCount);
        Assert.Equal(75.0, videoTitleCombined.Percentage, 1);
    }

    /// <summary>
    /// sampleSize &lt;= 0 or &gt; 200 is rejected or clamped per V5 input validation (Pitfall 4).
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(201)]
    [InlineData(int.MaxValue)]
    public void SampleSize_Validation_BoundsInput(int invalidSampleSize)
    {
        // MetadataAuditAggregator.ValidateSampleSize should clamp or throw for out-of-range values
        // Never return a value outside 1..200
        var clamped = MetadataAuditAggregator.ValidateSampleSize(invalidSampleSize);
        Assert.InRange(clamped, 1, 200);
    }

    /// <summary>
    /// A realistic KernelMemory point — top-level {id, payload, tags} where the chunk text is
    /// nested inside the "payload" JSON string and only KernelMemory-internal tags are present —
    /// reports chunk_text PRESENT (via the nested "text") and the enrichment fields ABSENT.
    /// Regression guard for the Vultr UAT finding that flat top-level matching read 0% for
    /// everything, including chunk_text that actually exists nested.
    /// </summary>
    [Fact]
    public void Coverage_KernelMemoryNestedShape_DetectsNestedChunkText()
    {
        var nestedPayload = JsonSerializer.Serialize(new
        {
            url = "",
            schema = "20231218A",
            file = "memory.txt",
            text = "AI Capability: the bot cannot access the internet.",
            last_update = "2026-06-01T15:17:17",
        });

        var point = MakePayload(new Dictionary<string, string?>
        {
            ["id"] = "d=doc//p=part",
            ["payload"] = nestedPayload,
        });
        // Add the tags array (string[] — MakePayload only handles string values)
        point["tags"] = JsonSerializer.SerializeToElement(new[]
        {
            "__document_id:abc", "__file_type:text/plain", "chatid:xyz", "memory:LongTermMemory",
        });

        var result = MetadataAuditAggregator.BuildCoverage(new[] { point });

        var chunkText = result.FieldCoverage.First(f => f.FieldName == "chunk_text");
        Assert.Equal(1, chunkText.PresentCount);
        Assert.Equal(100.0, chunkText.Percentage, 1);

        foreach (var absent in new[] { "video_title", "channel_name", "upload_date", "timestamp_position" })
        {
            var coverage = result.FieldCoverage.First(f => f.FieldName == absent);
            Assert.Equal(0, coverage.PresentCount);
        }
    }

    /// <summary>
    /// When Phase 20 stores metadata as KernelMemory tags ("channel_name:…"), FlattenPayload
    /// surfaces it and the coverage check counts the field as PRESENT.
    /// </summary>
    [Fact]
    public void Coverage_TagStoredMetadata_IsDetected()
    {
        var point = new Dictionary<string, JsonElement>
        {
            ["id"] = JsonSerializer.SerializeToElement("d=doc//p=part"),
            ["tags"] = JsonSerializer.SerializeToElement(new[]
            {
                "channel_name:Acme Channel", "memory:LongTermMemory",
            }),
        };

        var result = MetadataAuditAggregator.BuildCoverage(new[] { point });

        var channelName = result.FieldCoverage.First(f => f.FieldName == "channel_name");
        Assert.Equal(1, channelName.PresentCount);
        Assert.Equal(100.0, channelName.Percentage, 1);
    }

    /// <summary>
    /// FlattenPayload exposes nested-payload properties and parsed tag keys, while preserving
    /// the top-level keys — this is what feeds the endpoint's rawPayloadKeys discovery output.
    /// </summary>
    [Fact]
    public void FlattenPayload_SurfacesNestedAndTagKeys()
    {
        var point = new Dictionary<string, JsonElement>
        {
            ["id"] = JsonSerializer.SerializeToElement("d=doc//p=part"),
            ["payload"] = JsonSerializer.SerializeToElement(
                JsonSerializer.Serialize(new { text = "hello", file = "memory.txt" })),
            ["tags"] = JsonSerializer.SerializeToElement(new[] { "chatid:xyz", "memory:LongTermMemory" }),
        };

        var flat = MetadataAuditAggregator.FlattenPayload(point);

        Assert.Contains("id", flat.Keys);     // top-level preserved
        Assert.Contains("text", flat.Keys);    // nested payload property surfaced
        Assert.Contains("file", flat.Keys);    // nested payload property surfaced
        Assert.Contains("chatid", flat.Keys);  // tag key surfaced
        Assert.Contains("memory", flat.Keys);  // tag key surfaced
    }

    // ─── Integration test (requires running Qdrant via live Vultr or local port-forward) ─────

    /// <summary>
    /// GET /api/admin/metadata-audit returns 200 JSON containing sampleSize, aggregated, and collections.
    /// Requires a running chat-copilot WebAPI with an accessible Qdrant instance.
    ///
    /// Skip this test when no live Qdrant endpoint is available; run manually via port-forward.
    /// </summary>
    [Fact(Skip = "Integration test requiring live Qdrant — run manually with port-forward")]
    public async Task Endpoint_Returns200WithStructure()
    {
        using var client = new HttpClient();
        client.BaseAddress = new Uri("http://localhost:3080");

        var response = await client.GetAsync("/api/admin/metadata-audit?sampleSize=5");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        var json = JsonDocument.Parse(body);
        var root = json.RootElement;

        // Must contain the three top-level keys
        Assert.True(root.TryGetProperty("sampleSize", out _),
            $"Expected 'sampleSize' in response: {body}");
        Assert.True(root.TryGetProperty("aggregated", out _),
            $"Expected 'aggregated' in response: {body}");
        Assert.True(root.TryGetProperty("collections", out _),
            $"Expected 'collections' in response: {body}");
    }
}
