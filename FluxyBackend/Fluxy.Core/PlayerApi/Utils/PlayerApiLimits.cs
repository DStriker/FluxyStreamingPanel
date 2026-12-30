namespace Fluxy.Core.PlayerApi.Utils
{
    /// <summary>
    /// Paging bounds every Player API list shares.
    /// </summary>
    public static class PlayerApiLimits
    {
        /// <summary>One-based page number when the request omits or misstates one.</summary>
        public const int DefaultPage = 1;

        /// <summary>Page size when the request omits or misstates one.</summary>
        public const int DefaultLimit = 50;

        /// <summary>Largest page size a request may ask for; larger values clamp to it.</summary>
        public const int MaxLimit = 200;
    }
}
