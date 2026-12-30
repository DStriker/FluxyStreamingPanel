using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Interfaces;
using Fluxy.Core.Requests.Repositories;
using Fluxy.Core.Requests.Utils;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.PublicAccess.Utils;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Requests.Services
{
    /// <summary>
    /// Best-effort production writer of the refused public-API request journal.
    /// </summary>
    /// <remarks>
    /// The recorder resolves the GeoIP network snapshot itself and truncates every free-text value
    /// to its stored column width. Any failure - GeoIP, insert or save - is logged and metered and
    /// never changes the guard's already-decided neutral 404.
    /// </remarks>
    public sealed class ApiRequestFailureRecorder : IApiRequestFailureRecorder
    {
        private readonly IApiRequestFailureRepository _failures;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IGeoIpResolver _geoIp;
        private readonly ILogger<ApiRequestFailureRecorder> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="ApiRequestFailureRecorder"/> class.
        /// </summary>
        /// <param name="failures">Repository the row is staged in.</param>
        /// <param name="unitOfWork">Commits the recorder's own save.</param>
        /// <param name="geoIp">Resolver supplying the network snapshot.</param>
        /// <param name="logger">Logger write failures are reported to.</param>
        public ApiRequestFailureRecorder(
            IApiRequestFailureRepository failures,
            IUnitOfWork unitOfWork,
            IGeoIpResolver geoIp,
            ILogger<ApiRequestFailureRecorder> logger)
        {
            _failures = failures;
            _unitOfWork = unitOfWork;
            _geoIp = geoIp;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task RecordAsync(
            RecordApiRequestFailure failure,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var geo = await _geoIp.ResolveAsync(failure.Ip, cancellationToken);
                var isp = geo.IsUnknown ? null : Truncate(geo.Organization, ApiRequestFailureListLimits.IspMaxLength);
                var country = geo.IsUnknown
                    ? null
                    : Truncate(geo.CountryCode, ApiRequestFailureListLimits.CountryCodeLength);

                await _failures.AddAsync(
                    new NewApiRequestFailure
                    {
                        SubscriptionData = Truncate(
                            failure.SubscriptionData,
                            ApiRequestFailureListLimits.SubscriptionDataMaxLength),
                        Reason = failure.Reason,
                        Ip = Truncate(failure.Ip, ApiRequestFailureListLimits.IpMaxLength) ?? "unknown",
                        Isp = isp,
                        CountryCode = country,
                        Description = Truncate(
                            failure.Description,
                            ApiRequestFailureListLimits.DescriptionMaxLength) ?? string.Empty
                    },
                    cancellationToken);

                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "A refused public API request could not be recorded in the failure journal.");
                PublicApiMetrics.FailureRecordFailures.Add(1);
            }
        }

        private static string? Truncate(string? value, int maxLength)
        {
            if (value is null)
            {
                return null;
            }

            return value.Length <= maxLength ? value : value[..maxLength];
        }
    }
}
