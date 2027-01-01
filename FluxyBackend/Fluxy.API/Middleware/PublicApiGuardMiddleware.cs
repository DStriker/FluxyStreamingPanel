using System.Reflection;
using System.Text.Json;
using Fluxy.API.Contracts.Common;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Fluxy.API.Middleware
{
    /// <summary>
    /// Sends every request under a public-API prefix through the shared guard before its endpoint
    /// runs, and answers every refusal with the endpoint's neutral 404 envelope.
    /// </summary>
    /// <remarks>
    /// The middleware only assembles the request facts and maps the guard's decision to HTTP. All
    /// rule evaluation lives in <see cref="IPublicApiGuard"/> in the application layer, so the
    /// fixed order and the throttle matrix are testable without a host.
    /// </remarks>
    public sealed class PublicApiGuardMiddleware
    {
        private static readonly JsonSerializerOptions BodyOptions = new(JsonSerializerDefaults.Web);

        private readonly RequestDelegate _next;
        private readonly ILogger<PublicApiGuardMiddleware> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PublicApiGuardMiddleware"/> class.
        /// </summary>
        /// <param name="next">Next middleware in the pipeline.</param>
        /// <param name="logger">Logger for missing endpoint metadata defects and refusals.</param>
        public PublicApiGuardMiddleware(
            RequestDelegate next,
            ILogger<PublicApiGuardMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        /// <summary>Evaluates the guard for public prefixes and passes everything else through.</summary>
        /// <param name="context">The current request.</param>
        /// <param name="guard">The shared guard service.</param>
        public async Task InvokeAsync(HttpContext context, IPublicApiGuard guard)
        {
            if (!PublicApiPaths.Matches(context.Request.Path))
            {
                await _next(context);

                return;
            }

            var metadata = FindMetadata(context);

            if (metadata is null)
            {
                // Programming defect: the guard still applies blacklist/UA/throttle, and identity
                // resolution is skipped until the controller is annotated.
                _logger.LogWarning(
                    "The public API path {Path} reached the guard without PublicApiEndpoint metadata; " +
                    "blacklist, user-agent and throttle still apply and identity resolution is skipped.",
                    context.Request.Path);
            }

            var accessKind = metadata?.AccessKind ?? PublicApiAccessKind.None;
            var request = new PublicApiGuardRequest
            {
                AccessKind = accessKind,
                PlaylistId = accessKind switch
                {
                    PublicApiAccessKind.PlaylistId => ReadValue(context, "playlistId"),
                    PublicApiAccessKind.PlaylistIdOrMac =>
                        ReadValue(context, "access")
                        ?? ReadValue(context, "playlistId")
                        ?? ReadValue(context, "mac"),
                    _ => null
                },
                MagMac = accessKind is PublicApiAccessKind.Mac
                    ? ReadValue(context, "mac")
                    : accessKind is PublicApiAccessKind.Portal
                        ? ReadQuery(context, "mac") ?? ReadCookie(context, "mac")
                        : null,
                PlayToken = accessKind switch
                {
                    PublicApiAccessKind.PlayToken =>
                        ReadQuery(context, "token") ?? ReadQuery(context, "play_token"),
                    PublicApiAccessKind.PlaylistIdOrMac =>
                        ReadQuery(context, "play_token") ?? ReadQuery(context, "token"),
                    PublicApiAccessKind.Portal =>
                        ReadBearer(context)
                        ?? ReadCookie(context, "token")
                        ?? ReadCookie(context, "access_token"),
                    _ => null
                },
                RemoteAddress = context.Connection.RemoteIpAddress?.ToString(),
                ForwardedFor = ReadForwardedFor(context),
                UserAgent = context.Request.Headers["User-Agent"].FirstOrDefault(),
                AllowInactiveSubscription = metadata?.AllowInactiveSubscription ?? false,
                PortalType = accessKind is PublicApiAccessKind.Portal
                    ? LowerQuery(context, "type")
                    : null,
                PortalAction = accessKind is PublicApiAccessKind.Portal
                    ? LowerQuery(context, "action")
                    : null,
                PortalDeviceId = accessKind is PublicApiAccessKind.Portal
                    ? PortalDeviceOf(context)
                    : null
            };

            var decision = await guard.EvaluateAsync(request, context.RequestAborted);

            if (decision.Allowed)
            {
                context.Items[PublicApiGuardItems.DecisionKey] = decision;
                await _next(context);

                return;
            }

            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";

            var body = new MessageResponse
            {
                Code = metadata?.RefusalCode ?? "not_found",
                Message = metadata?.RefusalMessage ?? "The requested resource was not found."
            };

            await context.Response.WriteAsync(
                JsonSerializer.Serialize(body, BodyOptions),
                context.RequestAborted);
        }

        private static PublicApiEndpointMetadata? FindMetadata(HttpContext context)
        {
            var endpoint = context.GetEndpoint();

            if (endpoint?.Metadata.GetMetadata<PublicApiEndpointAttribute>() is { } attribute)
            {
                return attribute.Metadata;
            }

            if (endpoint?.Metadata.GetMetadata<PublicApiEndpointMetadata>() is { } metadata)
            {
                return metadata;
            }

            return endpoint?.Metadata
                .GetMetadata<ControllerActionDescriptor>()?
                .ControllerTypeInfo
                .GetCustomAttribute<PublicApiEndpointAttribute>(inherit: true)?
                .Metadata;
        }

        private static string? ReadValue(HttpContext context, string name)
            => context.Request.RouteValues.TryGetValue(name, out var route) && route is not null
                ? route.ToString()
                : ReadQuery(context, name);

        private static string? ReadQuery(HttpContext context, string name)
        {
            var values = context.Request.Query[name];

            return values.Count > 0 ? values[0] : null;
        }

        private static string? ReadForwardedFor(HttpContext context)
        {
            var value = context.Request.Headers["X-Forwarded-For"].ToString();

            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        private static string? ReadCookie(HttpContext context, string name)
        {
            var value = context.Request.Cookies[name]?.Trim();

            return string.IsNullOrEmpty(value) ? null : value;
        }

        private static string? ReadBearer(HttpContext context)
        {
            var header = context.Request.Headers.Authorization.ToString().Trim();

            const string Scheme = "Bearer ";

            if (!header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var token = header[Scheme.Length..].Trim();

            return string.IsNullOrEmpty(token) ? null : token;
        }

        private static string? LowerQuery(HttpContext context, string name)
        {
            var value = ReadQuery(context, name)?.Trim();

            return string.IsNullOrEmpty(value) ? null : value.ToLowerInvariant();
        }

        private static string? PortalDeviceOf(HttpContext context)
        {
            var deviceId = ReadQuery(context, "device_id")?.Trim();

            if (!string.IsNullOrEmpty(deviceId))
            {
                return deviceId;
            }

            var serial = ReadQuery(context, "sn")?.Trim();

            return string.IsNullOrEmpty(serial) ? null : serial;
        }
    }
}
