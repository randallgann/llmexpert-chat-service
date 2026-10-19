// Copyright (c) Microsoft. All rights reserved.

// Issue #13 P2: citations carry the import's identity (document id, content id, title, URL and, for video
// sources, the segment's start and end), and the import writes its segments without a UTF-8 BOM.

using System.Net;
using System.Text;
using System.Text.Json;
using CopilotChat.WebApi.Auth;
using CopilotChat.WebApi.Controllers;
using CopilotChat.WebApi.Models.Request;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Services;
using CopilotChat.WebApi.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.KernelMemory;
using Microsoft.KernelMemory.Context;
using NSubstitute;
using Xunit;

#pragma warning disable IDE0130 // Same namespace as the other tests in this project.
namespace CopilotChat.IntegrationTests;
#pragma warning restore IDE0130

public class CitationFieldsTests
{
    private const string Link = "cc-u-c-default/content_6f1c0d2e-4b7a-4c1e-9a1b-2d3e4f5a6b7c_007/abc";
    private const string WatchUrl = "https://www.youtube.com/watch?v=jNQXAC9IVRw";

    // The API's options (Program.cs): camelCase.
    private static readonly JsonSerializerOptions s_apiJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static (Citation Citation, Citation.Partition Partition) Fixture(string? contentType = "youtube", string startTime = "12.3", string endTime = "18.0")
    {
        Citation.Partition partition = new() { Text = "the elephants have long trunks", Relevance = 0.8f };
        if (contentType != null)
        {
            partition.Tags["content_type"] = new List<string?> { contentType };
        }

        partition.Tags["content_id"] = new List<string?> { "6f1c0d2e-4b7a-4c1e-9a1b-2d3e4f5a6b7c" };
        partition.Tags["content_title"] = new List<string?> { "Me at the zoo" };
        partition.Tags["content_url"] = new List<string?> { WatchUrl };
        partition.Tags["start_time"] = new List<string?> { startTime };
        partition.Tags["end_time"] = new List<string?> { endTime };
        Citation citation = new()
        {
            DocumentId = "content_6f1c0d2e-4b7a-4c1e-9a1b-2d3e4f5a6b7c_007",
            SourceName = "content_6f1c0d2e-4b7a-4c1e-9a1b-2d3e4f5a6b7c_007.txt",
            SourceContentType = "text/plain",
            Link = Link,
        };
        citation.Partitions.Add(partition);
        return (citation, partition);
    }

    [Fact]
    public void TheOverloadFillsEveryFieldFromTheTags()
    {
        var (citation, partition) = Fixture();

        var source = CitationSource.FromKernelMemoryCitation(citation, partition);

        Assert.Equal("content_6f1c0d2e-4b7a-4c1e-9a1b-2d3e4f5a6b7c_007", source.DocumentId);
        Assert.Equal("6f1c0d2e-4b7a-4c1e-9a1b-2d3e4f5a6b7c", source.ContentId);
        Assert.Equal("Me at the zoo", source.ContentTitle);
        Assert.Equal(WatchUrl, source.ContentUrl);
        Assert.Equal(12.3, source.StartSeconds);
        Assert.Equal(18.0, source.EndSeconds);
    }

    [Fact]
    public void TheLegacyFiveFieldsAreWhatTheThreeArgumentOverloadGives()
    {
        var (citation, partition) = Fixture();

        var legacy = CitationSource.FromKernelMemoryCitation(citation, partition.Text, partition.Relevance);
        var source = CitationSource.FromKernelMemoryCitation(citation, partition);

        Assert.Equal(
            (legacy.Link, legacy.SourceContentType, legacy.SourceName, legacy.Snippet, legacy.RelevanceScore),
            (source.Link, source.SourceContentType, source.SourceName, source.Snippet, source.RelevanceScore));
        Assert.Null(legacy.DocumentId);
        Assert.Null(legacy.StartSeconds);
    }

    [Fact]
    public void AbsentTagsLeaveTheFieldsNull()
    {
        Citation.Partition partition = new() { Text = "plain memory", Relevance = 0.5f };
        Citation citation = new() { Link = "copilot-chat/doc/file", SourceName = "doc.txt" };

        var source = CitationSource.FromKernelMemoryCitation(citation, partition);

        Assert.Null(source.DocumentId);
        Assert.Null(source.ContentId);
        Assert.Null(source.ContentTitle);
        Assert.Null(source.ContentUrl);
        Assert.Null(source.StartSeconds);
        Assert.Null(source.EndSeconds);
        Assert.Equal("plain memory", source.Snippet);
    }

    [Theory]
    [InlineData("upload")]
    [InlineData("url")]
    [InlineData(null)]
    public void OnlyAVideoSourceCarriesTimes(string? contentType)
    {
        var (citation, partition) = Fixture(contentType);

        var source = CitationSource.FromKernelMemoryCitation(citation, partition);

        Assert.Null(source.StartSeconds);
        Assert.Null(source.EndSeconds);
        Assert.Equal("Me at the zoo", source.ContentTitle);
        Assert.Equal(WatchUrl, source.ContentUrl);
    }

    [Theory]
    [InlineData("video_transcript", "61.0", 61.0)]
    [InlineData("YouTube", "0.0", 0.0)]
    [InlineData("youtube", "12,3", null)]
    [InlineData("youtube", "soon", null)]
    [InlineData("youtube", "NaN", null)]
    public void TimesParseWithTheInvariantCultureAndGarbageIsNull(string contentType, string startTime, double? expected)
    {
        var (citation, partition) = Fixture(contentType, startTime);
        Assert.Equal(expected, CitationSource.FromKernelMemoryCitation(citation, partition).StartSeconds);
    }

    [Fact]
    public void TheApiSerializesTheNewFieldsInCamelCaseAndOldStoredJsonReadsAsNull()
    {
        var (citation, partition) = Fixture();
        var source = CitationSource.FromKernelMemoryCitation(citation, partition);

        var json = JsonSerializer.Serialize(source, s_apiJson);
        using var parsed = JsonDocument.Parse(json);
        foreach (var name in new[] { "link", "sourceName", "snippet", "relevanceScore", "documentId", "contentId", "contentTitle", "contentUrl", "startSeconds", "endSeconds" })
        {
            Assert.True(parsed.RootElement.TryGetProperty(name, out _), name);
        }

        Assert.Equal(12.3, parsed.RootElement.GetProperty("startSeconds").GetDouble());

        // The filesystem store's default options, reading a citation persisted before this change.
        var old = JsonSerializer.Deserialize<CitationSource>(
            """{"Link":"l","SourceContentType":"text/plain","SourceName":"n","Snippet":"s","RelevanceScore":0.5}""")!;
        Assert.Equal("l", old.Link);
        Assert.Null(old.DocumentId);
        Assert.Null(old.StartSeconds);
    }

    private sealed class OkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    [Fact]
    public async Task TheImportWritesSegmentsWithoutAByteOrderMark()
    {
        var written = new List<byte[]>();
        var memory = Substitute.For<IKernelMemory>();
        memory
            .ImportDocumentAsync(Arg.Do<DocumentUploadRequest>(r =>
            {
                using var copy = new MemoryStream();
                r.Files[0].FileContent.CopyTo(copy);
                written.Add(copy.ToArray());
            }), Arg.Any<IContext?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("doc"));

        var httpClientFactory = Substitute.For<IHttpClientFactory>();
#pragma warning disable CA2000 // The controller's collection manager owns the client for the test's lifetime.
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new OkHandler()));
#pragma warning restore CA2000
        var qdrant = new QdrantCollectionManager(new ConfigurationBuilder().Build(), httpClientFactory, NullLogger<QdrantCollectionManager>.Instance);
        var sessions = new ChatSessionRepository(
            Substitute.For<IStorageContext<ChatSession>>(),
            new ChatParticipantRepository(Substitute.For<IStorageContext<ChatParticipant>>()));
        var controller = new TranscriptImportController(
            NullLogger<TranscriptImportController>.Instance, Substitute.For<IAuthInfo>(), qdrant, sessions,
            Substitute.For<IKernelManager>(), memory);

        await controller.ImportContentAsync(new ImportContentRequest
        {
            UserId = "user-1",
            ChannelId = "ctx-1",
            ContentId = "6f1c0d2e-4b7a-4c1e-9a1b-2d3e4f5a6b7c",
            ContentTitle = "Me at the zoo",
            ContentUrl = WatchUrl,
            SourceType = "youtube",
            Segments = new List<ContentSegment> { new() { Text = "the elephants", StartTime = 12.3, EndTime = 18.0 } },
        });

        var bytes = Assert.Single(written);
        Assert.Equal(Encoding.UTF8.GetBytes("Content: "), bytes[..9]);
        Assert.StartsWith("Content: Me at the zoo\nURL: " + WatchUrl, Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }
}
