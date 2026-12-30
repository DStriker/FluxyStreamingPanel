namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// The server section of the Player API base info: settings service name and timezone plus
    /// the main server's public host and port.
    /// </summary>
    public sealed record PlayerApiServerInfo
    {
        /// <summary>Panel service name from the installation settings.</summary>
        public required string Name { get; init; }

        /// <summary>Main server hostname when present, otherwise its IP or the fallback IP.</summary>
        public required string Host { get; init; }

        /// <summary>Main server port, or the fallback port when no row exists.</summary>
        public required int Port { get; init; }

        /// <summary>Installation display time zone.</summary>
        public required string Timezone { get; init; }
    }
}
