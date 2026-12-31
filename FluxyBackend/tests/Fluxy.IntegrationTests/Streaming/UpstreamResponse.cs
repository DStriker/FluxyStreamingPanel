namespace Fluxy.IntegrationTests.Streaming
{
    internal sealed record UpstreamResponse(
        int StatusCode,
        byte[]? Body = null,
        string? ContentType = null,
        string? ContentRange = null,
        string? Location = null,
        long? ContentLength = null,
        IReadOnlyDictionary<string, string>? AdditionalHeaders = null,
        Func<Stream, CancellationToken, Task>? WriteBody = null);
}
