using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.IntegrationTests.Streaming
{
    public sealed record ConnectionRow(
        Guid Id,
        ConnectionStreamKind StreamKind,
        Guid StreamId,
        Guid? ServerId,
        string Ip,
        string? UserAgent,
        string? CountryCode,
        string? Isp,
        DateTimeOffset StartedAt,
        DateTimeOffset? EndedAt,
        int? BroadcastPid);
}
