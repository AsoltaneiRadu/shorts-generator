using System.ComponentModel;
using Arsenal.Core;
using Microsoft.Extensions.AI;

namespace Arsenal.Tools;

public sealed record PublishedTopic(string Subject, string PublishedOn);

/// <summary>Date fixe pentru faza 1; în faza 5 citește din SQLite.</summary>
public static class PublishHistoryTool
{
    private static readonly IReadOnlyList<PublishedTopic> Sample =
    [
        new("M1 Abrams", "2026-10-24"),
        new("SR-71 Blackbird", "2026-10-23")
    ];

    public static AIFunction Create() => AIFunctionFactory.Create(Get, "get_publish_history");

    [Description("Returns the topics already published on the channel, newest first.")]
    private static ToolResult<IReadOnlyList<PublishedTopic>> Get(
        [Description("How many topics to return, from 1 to 20.")] int limit = 10) =>
        limit is < 1 or > 20
            ? ToolResult<IReadOnlyList<PublishedTopic>>.Fail("invalid_limit", "limit trebuie să fie între 1 și 20.")
            : ToolResult<IReadOnlyList<PublishedTopic>>.Ok([.. Sample.Take(limit)]);
}
