// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Processes.TranscriptIngest;

/// <summary>
/// Event payload for the TranscriptIngest process Start event.
/// All fields are primitive-only (string, double, int) — no form-file or stream types.
/// LocalRuntime serializes KernelProcessEvent.Data across step boundaries via JSON (Pitfall #4).
/// </summary>
internal sealed class TranscriptPrepareInput
{
    /// <summary>Authenticated user ID.</summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>Channel ID used as contextId for collection routing (dual-collection: "default" type).</summary>
    public string ChannelId { get; set; } = string.Empty;

    /// <summary>Video ID identifying the source video.</summary>
    public string VideoId { get; set; } = string.Empty;

    /// <summary>Human-readable video title for metadata tagging.</summary>
    public string VideoTitle { get; set; } = string.Empty;

    /// <summary>URL of the source video for metadata tagging.</summary>
    public string VideoUrl { get; set; } = string.Empty;

    /// <summary>Segment start time in seconds (tagged as "start_time" with F1 format).</summary>
    public double StartTime { get; set; }

    /// <summary>Segment end time in seconds (tagged as "end_time" with F1 format).</summary>
    public double EndTime { get; set; }

    /// <summary>Transcript text content for this segment.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Zero-based segment index used in the file name template: transcript_{VideoId}_{SegmentIndex:000}.txt</summary>
    public int SegmentIndex { get; set; }

    /// <summary>Unique import batch ID shared across all segments of a single import operation.</summary>
    public string ImportId { get; set; } = string.Empty;

    /// <summary>KernelMemory document ID for this segment.</summary>
    public string DocumentId { get; set; } = string.Empty;
}
