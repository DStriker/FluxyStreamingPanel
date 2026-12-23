namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>
    /// One tariff plan as a client reads it: only the fields a plan chooser draws.
    /// </summary>
    /// <remarks>
    /// Cost, user-group identifiers and counts, strict STB, restream, multiple-country flags,
    /// timestamps and bouquet identifiers are deliberately absent.
    /// </remarks>
    public sealed record ClientTariffPlanItemResponse
    {
        /// <summary>Identifier of the plan, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Whether the plan is a free trial.</summary>
        public required bool IsTrial { get; init; }

        /// <summary>How much of the validity period the plan lasts for.</summary>
        public required int DurationValue { get; init; }

        /// <summary>Unit of the validity period: hours, days, months or years.</summary>
        public required string DurationUnit { get; init; }

        /// <summary>Whether the plan may be delivered as an M3U playlist.</summary>
        public required bool SupportsM3u { get; init; }

        /// <summary>Whether the plan may be delivered to a MAG device.</summary>
        public required bool SupportsMag { get; init; }

        /// <summary>Whether the plan may be delivered to an Enigma2 device.</summary>
        public required bool SupportsEnigma2 { get; init; }

        /// <summary>Whether the plan may be delivered as an MPEG-TS stream.</summary>
        public required bool OutputMpegTs { get; init; }

        /// <summary>Whether the plan may be delivered as an HLS stream.</summary>
        public required bool OutputHls { get; init; }

        /// <summary>How many devices may be connected at the same time.</summary>
        public required int MaxConnections { get; init; }

        /// <summary>The names of the bouquets the plan delivers, in the bouquets' own order.</summary>
        public required IReadOnlyList<string> BouquetNames { get; init; }
    }
}
