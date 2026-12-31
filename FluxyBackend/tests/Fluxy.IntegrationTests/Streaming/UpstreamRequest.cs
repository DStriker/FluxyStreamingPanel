namespace Fluxy.IntegrationTests.Streaming
{
    internal sealed record UpstreamRequest(
        string Method,
        string Path,
        IReadOnlyDictionary<string, string> Headers)
    {
        public string? Header(string name)
            => Headers.TryGetValue(name, out var value) ? value : null;
    }
}
