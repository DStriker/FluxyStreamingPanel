using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Fluxy.IntegrationTests.Infrastructure
{
    /// <summary>
    /// Lets a test declare the socket peer address of a TestServer request with the
    /// <c>X-Test-Remote-IP</c> header. TestServer otherwise exposes no <c>RemoteIpAddress</c>, and
    /// the public-API guard's trusted-proxy rules need one to decide whether an
    /// <c>X-Forwarded-For</c> header is trusted.
    /// </summary>
    public sealed class TestRemoteAddressStartupFilter : IStartupFilter
    {
        public const string HeaderName = "X-Test-Remote-IP";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    var header = context.Request.Headers[HeaderName].FirstOrDefault();

                    if (IPAddress.TryParse(header, out var address))
                    {
                        context.Connection.RemoteIpAddress = address;
                    }

                    await nextMiddleware();
                });

                next(app);
            };
    }
}
