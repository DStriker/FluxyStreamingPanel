namespace Fluxy.Core.Epg.Options
{
    /// <summary>
    /// How the scheduled guide refresh runs and how long the public guide cache keeps an
    /// answer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Bound from the <c>Epg</c> configuration section. The type lives in Core rather than in
    /// the layer that binds it because two layers read it: the application services that
    /// schedule and execute the refresh, and the data access cache that reads
    /// <see cref="GuideCacheTtlSeconds"/>. It is the same reason <c>BackupsOptions</c> lives
    /// here.
    /// </para>
    /// <para>
    /// The schedule is deployment configuration, not a database setting: there is no admin
    /// screen for it and no table behind it. Exactly one of <see cref="RefreshTime"/> and
    /// <see cref="RefreshInterval"/> is configured when <see cref="Enabled"/> is true, and at
    /// most one is configured always - the validation rules in the application layer own the
    /// exact rule and the messages naming each setting.
    /// </para>
    /// </remarks>
    public sealed class EpgOptions
    {
        /// <summary>Configuration section these values are bound from.</summary>
        public const string SectionName = "Epg";

        /// <summary>Whether the scheduled refresh runs at all. Off by default.</summary>
        public bool Enabled { get; set; }

        /// <summary>How long the scheduler waits between two due-check ticks, in seconds.</summary>
        public int TickSeconds { get; set; } = 60;

        /// <summary>
        /// Local time of day the daily refresh runs, as <c>HH:mm</c> in <see cref="TimeZone"/>,
        /// or null/whitespace when daily mode is not configured.
        /// </summary>
        public string? RefreshTime { get; set; }

        /// <summary>
        /// Elapsed interval between two refreshes, or null when interval mode is not
        /// configured. Must be greater than zero when set.
        /// </summary>
        public TimeSpan? RefreshInterval { get; set; }

        /// <summary>Time zone identifier the daily schedule is evaluated in.</summary>
        public string TimeZone { get; set; } = "UTC";

        /// <summary>
        /// Per-request timeout for fetching one source, in seconds. Defaults to 300 s so a large
        /// plain XML guide can finish on a modest link.
        /// </summary>
        public int RequestTimeoutSeconds { get; set; } = 300;

        /// <summary>
        /// Largest compressed wire download accepted for one source, in bytes. Applies to gzip
        /// and zip payloads only; a plain XML document is capped by
        /// <see cref="MaxDecompressedBytes"/> instead.
        /// </summary>
        public long MaxDownloadBytes { get; set; } = 25L * 1024 * 1024;

        /// <summary>
        /// Largest decoded payload accepted for one source, in bytes; also the wire-byte cap for
        /// a plain XML guide document and the parser's character cap. Defaults to 512 MiB, sized
        /// for real multi-day XMLTV guides. Gzip and zip wire bytes are capped separately by
        /// <see cref="MaxDownloadBytes"/>.
        /// </summary>
        public long MaxDecompressedBytes { get; set; } = 536_870_912;

        /// <summary>
        /// Largest number of programme elements one source may carry. This is a secondary guard
        /// aligned with the 512 MiB decoded/plain XML byte cap, which is the primary size limit;
        /// the parser counts every programme element (valid or skipped) and the default is
        /// 1,000,000.
        /// </summary>
        public int MaxProgrammesPerSource { get; set; } = 1_000_000;

        /// <summary>How long the public guide XML stays cached, in seconds.</summary>
        public int GuideCacheTtlSeconds { get; set; } = 3600;
    }
}
