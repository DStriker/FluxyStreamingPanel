using Fluxy.Core.PublicAccess.Outcomes;
using Microsoft.AspNetCore.Http;

namespace Fluxy.API.Middleware
{
    /// <summary>
    /// The <see cref="HttpContext.Items"/> key under which the guard middleware stores the
    /// decision of an admitted public-API request.
    /// </summary>
    /// <remarks>
    /// The player API's endpoint-level misses record a failure row through the shared recorder
    /// with the same resolved client address the guard used, rather than trusting the raw socket
    /// peer again. A missing item falls back to the socket address.
    /// </remarks>
    public static class PublicApiGuardItems
    {
        /// <summary>Key the admitted request's guard decision is stored under.</summary>
        public const string DecisionKey = "Fluxy.API.PublicApi.GuardDecision";

        /// <summary>Reads the stored decision, or null when none was stored.</summary>
        /// <param name="context">The current request.</param>
        public static PublicApiGuardDecision? DecisionOf(HttpContext context)
            => context.Items.TryGetValue(DecisionKey, out var value)
                ? value as PublicApiGuardDecision
                : null;
    }
}
