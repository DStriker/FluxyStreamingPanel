using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Fluxy.IntegrationTests.Streaming
{
    /// <summary>
    /// A minimal loopback HTTP/1.1 server for upstream source tests: one request per connection,
    /// scripted response statuses/headers/bodies and optional streaming body writers.
    /// </summary>
    internal sealed class FakeUpstreamServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _acceptLoop;
        private readonly object _gate = new();
        private readonly List<UpstreamRequest> _requests = [];
        private Func<UpstreamRequest, CancellationToken, Task<UpstreamResponse>> _handler =
            (_, _) => Task.FromResult(new UpstreamResponse(404));

        public FakeUpstreamServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(AcceptLoopAsync);
        }

        public int Port { get; }

        public string BaseUrl => $"http://127.0.0.1:{Port}";

        public Func<UpstreamRequest, CancellationToken, Task<UpstreamResponse>> Handler
        {
            get
            {
                lock (_gate)
                {
                    return _handler;
                }
            }

            set
            {
                lock (_gate)
                {
                    _handler = value;
                }
            }
        }

        public IReadOnlyList<UpstreamRequest> Requests
        {
            get
            {
                lock (_gate)
                {
                    return _requests.ToList();
                }
            }
        }

        public string Url(string path) => BaseUrl + path;

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();

            try
            {
                await _acceptLoop;
            }
            catch (Exception)
            {
            }

            _stop.Dispose();
        }

        private async Task AcceptLoopAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;

                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }

                _ = Task.Run(() => HandleClientAsync(client));
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();

                try
                {
                    var request = await ReadRequestAsync(stream, _stop.Token);

                    if (request is null)
                    {
                        return;
                    }

                    lock (_gate)
                    {
                        _requests.Add(request);
                    }

                    var handler = Handler;
                    var response = await handler(request, _stop.Token);

                    await WriteResponseAsync(stream, response, _stop.Token);
                }
                catch (OperationCanceledException)
                {
                }
                catch (IOException)
                {
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        private static async Task<UpstreamRequest?> ReadRequestAsync(
            NetworkStream stream,
            CancellationToken cancellationToken)
        {
            var buffer = new byte[8192];
            var builder = new StringBuilder();
            var end = -1;

            while (end < 0)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken);

                if (read == 0)
                {
                    return null;
                }

                builder.Append(Encoding.ASCII.GetString(buffer, 0, read));
                end = builder.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal);

                if (builder.Length > 65_536)
                {
                    return null;
                }
            }

            var headerBlock = builder.ToString()[..end];
            var lines = headerBlock.Split("\r\n");
            var requestLine = lines[0].Split(' ');

            if (requestLine.Length < 2)
            {
                return null;
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (var index = 1; index < lines.Length; index++)
            {
                var colon = lines[index].IndexOf(':');

                if (colon <= 0)
                {
                    continue;
                }

                var name = lines[index][..colon].Trim();
                var value = lines[index][(colon + 1)..].Trim();

                if (headers.TryGetValue(name, out var existing))
                {
                    headers[name] = existing + ", " + value;
                }
                else
                {
                    headers[name] = value;
                }
            }

            return new UpstreamRequest(requestLine[0], requestLine[1], headers);
        }

        private static async Task WriteResponseAsync(
            NetworkStream stream,
            UpstreamResponse response,
            CancellationToken cancellationToken)
        {
            var header = new StringBuilder();
            header.Append($"HTTP/1.1 {response.StatusCode} {ReasonPhrase(response.StatusCode)}\r\n");
            header.Append("Connection: close\r\n");

            if (!string.IsNullOrEmpty(response.Location))
            {
                header.Append($"Location: {response.Location}\r\n");
            }

            if (!string.IsNullOrEmpty(response.ContentType))
            {
                header.Append($"Content-Type: {response.ContentType}\r\n");
            }

            if (!string.IsNullOrEmpty(response.ContentRange))
            {
                header.Append($"Content-Range: {response.ContentRange}\r\n");
            }

            if (response.AdditionalHeaders is { Count: > 0 })
            {
                foreach (var pair in response.AdditionalHeaders)
                {
                    header.Append($"{pair.Key}: {pair.Value}\r\n");
                }
            }

            var body = response.Body ?? [];

            if (response.ContentLength is { } length)
            {
                header.Append($"Content-Length: {length}\r\n");
            }
            else if (response.WriteBody is null)
            {
                header.Append($"Content-Length: {body.Length}\r\n");
            }

            header.Append("\r\n");

            var headerBytes = Encoding.ASCII.GetBytes(header.ToString());
            await stream.WriteAsync(headerBytes, cancellationToken);

            if (response.WriteBody is not null)
            {
                await response.WriteBody(stream, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                return;
            }

            if (body.Length > 0)
            {
                await stream.WriteAsync(body, cancellationToken);
            }

            await stream.FlushAsync(cancellationToken);
        }

        private static string ReasonPhrase(int statusCode) => statusCode switch
        {
            200 => "OK",
            206 => "Partial Content",
            301 => "Moved Permanently",
            302 => "Found",
            303 => "See Other",
            307 => "Temporary Redirect",
            308 => "Permanent Redirect",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            416 => "Range Not Satisfiable",
            500 => "Internal Server Error",
            502 => "Bad Gateway",
            503 => "Service Unavailable",
            _ => "Status"
        };
    }
}

