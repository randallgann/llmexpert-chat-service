// Copyright (c) Microsoft. All rights reserved.

using System.Globalization;
using Microsoft.KernelMemory;

namespace CopilotChat.WebApi.Models.Storage;

/// <summary>
/// Information about a citation source.
/// This is a replica of the <see cref="Citation"/> class in Kernel Memory.
/// Creating a replica here is to avoid taking a direct dependency on Kernel Memory in our data model.
/// </summary>
public class CitationSource
{
    /// <summary>
    /// Link of the citation.
    /// </summary>
    public string Link { get; set; } = string.Empty;

    /// <summary>
    /// Type of source, e.g. PDF, Word, Chat, etc.
    /// </summary>
    public string SourceContentType { get; set; } = string.Empty;

    /// <summary>
    /// Name of the source, e.g. file name.
    /// </summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>
    /// The snippet of the citation.
    /// </summary>
    public string Snippet { get; set; } = string.Empty;

    /// <summary>
    /// Relevance score of the citation against the query.
    /// </summary>
    public double RelevanceScore { get; set; } = 0.0;

    /// <summary>
    /// Kernel Memory document id of the cited passage, e.g. content_&lt;ref&gt;_&lt;NNN&gt; (issue #13).
    /// </summary>
    public string? DocumentId { get; set; }

    /// <summary>
    /// The imported content's id (a video id, a YouTube id or a content source id), from the content_id tag.
    /// </summary>
    public string? ContentId { get; set; }

    /// <summary>
    /// The imported content's title, from the content_title tag.
    /// </summary>
    public string? ContentTitle { get; set; }

    /// <summary>
    /// The imported content's URL (a watch URL, or content://… for an upload), from the content_url tag.
    /// </summary>
    public string? ContentUrl { get; set; }

    /// <summary>
    /// Start of the cited segment in seconds, from the start_time tag. Video sources only: for an upload or a
    /// url the tag holds a chunk position, not a time.
    /// </summary>
    public double? StartSeconds { get; set; }

    /// <summary>
    /// End of the cited segment in seconds, from the end_time tag. Video sources only, as <see cref="StartSeconds"/>.
    /// </summary>
    public double? EndSeconds { get; set; }

    /// <summary>
    /// Import source types (the content_type tag) whose segments are timed parts of a video.
    /// </summary>
    private static readonly HashSet<string> s_videoContentTypes = new(StringComparer.OrdinalIgnoreCase) { "youtube", "video_transcript" };

    /// <summary>
    /// Converts a <see cref="Citation"/> and the cited partition to a <see cref="CitationSource"/>, carrying the
    /// import's identity from the partition tags (content_id, content_title, content_url, start_time, end_time).
    /// Missing or unparsable tags leave the field null.
    /// </summary>
    public static CitationSource FromKernelMemoryCitation(Citation citation, Citation.Partition partition)
    {
        var citationSource = FromKernelMemoryCitation(citation, partition.Text, partition.Relevance);
        citationSource.DocumentId = string.IsNullOrEmpty(citation.DocumentId) ? null : citation.DocumentId;
        citationSource.ContentId = Tag(partition, "content_id");
        citationSource.ContentTitle = Tag(partition, "content_title");
        citationSource.ContentUrl = Tag(partition, "content_url");

        var contentType = Tag(partition, "content_type");
        if (contentType != null && s_videoContentTypes.Contains(contentType))
        {
            citationSource.StartSeconds = Seconds(Tag(partition, "start_time"));
            citationSource.EndSeconds = Seconds(Tag(partition, "end_time"));
        }

        return citationSource;
    }

    private static string? Tag(Citation.Partition partition, string name)
    {
        return partition.Tags.TryGetValue(name, out var values) && values.Count > 0 && !string.IsNullOrEmpty(values[0])
            ? values[0]
            : null;
    }

    private static double? Seconds(string? value)
    {
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds)
            ? seconds
            : null;
    }

    /// <summary>
    /// Converts a <see cref="Citation"/> to a <see cref="CitationSource"/>.
    /// </summary>
    public static CitationSource FromKernelMemoryCitation(Citation citation, string snippet, double relevanceScore)
    {
        var citationSource = new CitationSource
        {
            Link = citation.Link,
            SourceContentType = citation.SourceContentType,
            SourceName = citation.SourceName,
            Snippet = snippet,
            RelevanceScore = relevanceScore
        };

        return citationSource;
    }
}
