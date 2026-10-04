// Copyright (c) Microsoft. All rights reserved.

using CopilotChat.WebApi.Plugins.Chat;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// The retrievers keep a <c>-default</c> collection hit only when its <c>content_type</c> tag is
/// recognised as transcript content. import-content tags the caller's sourceType, so
/// <c>youtube</c>/<c>upload</c>/<c>url</c> must be accepted alongside the legacy
/// <c>video_transcript</c>; otherwise imported content is searched and then dropped.
/// </summary>
public class TranscriptContentTypesTests
{
    [Theory]
    [InlineData("video_transcript")]
    [InlineData("youtube")]
    [InlineData("upload")]
    [InlineData("url")]
    [InlineData("YouTube")]
    public void AcceptsImportedContentTypes(string contentType)
    {
        Assert.True(TranscriptContentTypes.IsTranscriptContent(contentType));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("LongTermMemory")]
    [InlineData("chat_message")]
    public void RejectsOtherValues(string? contentType)
    {
        Assert.False(TranscriptContentTypes.IsTranscriptContent(contentType));
    }
}
