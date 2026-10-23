// Copyright (c) Microsoft. All rights reserved.

using System.Globalization;
using System.Text.Json;
using CopilotChat.WebApi.Models.Storage;
using Microsoft.KernelMemory;

namespace CopilotChat.WebApi.Plugins.Chat;

/// <summary>
/// The optional restriction of a chat request's transcript search to some content items (LLMExpert TC3,
/// a house-collection search such as <c>/v1/search/talks</c>). rag-widget sends the request variable
/// <c>contentIds</c>, a JSON array of strings, only when the search is restricted. Absent, the search is
/// exactly what it was before. Only the transcript collection is restricted; chat memories never are.
/// Both chat paths apply it: the legacy ChatPlugin (KernelMemoryRetriever, <see cref="BuildFilters"/>) and
/// the agent path that production runs (AgentMemoryPlugin, <see cref="BuildAgentFilters"/>).
/// </summary>
#pragma warning disable CA1515 // Public: the integration tests call it, as they do KernelMemoryRetriever.
public static class ContentIdFilter
#pragma warning restore CA1515
{
    /// <summary>The request variable that carries the ids.</summary>
    public const string VariableName = "contentIds";

    /// <summary>The partition tag every transcript import writes (TranscriptImportController).</summary>
    public const string ContentIdTag = "content_id";

    /// <summary>The chat id tag the unrestricted transcript search filters on (MemoryTags.TagChatId).</summary>
    public const string ChatIdTag = MemoryTags.TagChatId;

    /// <summary>The most ids one request may name; more is refused with 400.</summary>
    public const int MaxIds = 2000;

    /// <summary>
    /// Parse the variable. True with <paramref name="ids"/> null when it is absent, blank or an empty array
    /// (unrestricted); true with the ids (trimmed, blanks and duplicates dropped) for a JSON array of
    /// strings; false when it is anything else (malformed: the caller ignores it, with a warning).
    /// </summary>
    public static bool TryParse(string? raw, out IReadOnlyList<string>? ids)
    {
        ids = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        string[]? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<string[]>(raw);
        }
        catch (JsonException)
        {
            return false;
        }

        if (parsed is null)
        {
            return false;
        }

        var distinct = parsed
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        ids = distinct.Count > 0 ? distinct : null;
        return true;
    }

    /// <summary>
    /// The 400 detail for a variable naming more than <see cref="MaxIds"/> ids; null when it is acceptable
    /// (absent, malformed, which is ignored later, or within the cap).
    /// </summary>
    public static string? Refusal(string? raw)
    {
        if (TryParse(raw, out var ids) && ids is { Count: > MaxIds })
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{VariableName} names {ids.Count} content ids; at most {MaxIds} are allowed.");
        }

        return null;
    }

    /// <summary>
    /// The legacy path's filters (KernelMemoryRetriever). One filter per id, which Kernel Memory ORs. Each filter repeats the condition of the unrestricted
    /// transcript search (the chat id tag exactly as SearchMemoryAsync builds it there) and adds the
    /// <c>content_id</c> tag. The repetition is needed because Kernel Memory ORs a separate <c>filter</c>
    /// with the <c>filters</c> list: passed on its own, it would let every passage back in.
    /// </summary>
    public static List<MemoryFilter> BuildFilters(IEnumerable<string> ids)
    {
        return ids
            .Select(id => new MemoryFilter().ByTag(ChatIdTag, null!).ByTag(ContentIdTag, id))
            .ToList();
    }

    /// <summary>
    /// The agent path's filters (AgentMemoryPlugin). Its unrestricted transcript search has no condition (an
    /// empty filter), so each filter is the <c>content_id</c> tag alone, one per id, ORed. The caller passes
    /// them as <c>filters</c> with <c>filter: null</c>: an empty <c>filter</c> beside them would be ORed in
    /// and match every passage.
    /// </summary>
    public static List<MemoryFilter> BuildAgentFilters(IEnumerable<string> ids)
    {
        return ids.Select(id => new MemoryFilter().ByTag(ContentIdTag, id)).ToList();
    }
}
