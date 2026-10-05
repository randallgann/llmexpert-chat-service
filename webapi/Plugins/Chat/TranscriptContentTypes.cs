// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Plugins.Chat;

/// <summary>
/// The <c>content_type</c> tag values that mark imported knowledge content (transcripts,
/// documents, web pages) as retrievable "TranscriptContent" memories.
/// </summary>
/// <remarks>
/// The legacy import-transcript path tags <c>video_transcript</c>, but the import-content
/// endpoint tags the caller's sourceType (<c>youtube</c>, <c>upload</c>, <c>url</c>). The
/// retrievers used to accept only <c>video_transcript</c>, so everything imported through
/// import-content was found by search and then silently dropped from the prompt.
/// </remarks>
public static class TranscriptContentTypes
{
    private static readonly HashSet<string> s_values = new(StringComparer.OrdinalIgnoreCase)
    {
        "video_transcript",
        "youtube",
        "upload",
        "url",
    };

    public static bool IsTranscriptContent(string? contentType) =>
        contentType is not null && s_values.Contains(contentType);
}
