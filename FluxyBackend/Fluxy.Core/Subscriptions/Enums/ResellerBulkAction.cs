namespace Fluxy.Core.Subscriptions.Enums
{
    /// <summary>
    /// The six operations a reseller bulk request may run over a selection of its own
    /// subscriptions.
    /// </summary>
    /// <remarks>
    /// A mirror of the reseller-settable subset of <see cref="BulkSubscriptionAction"/> rather
    /// than a reuse of it: the admin enum holds <c>change-tariff</c>, <c>change-creator</c>,
    /// <c>delete</c> and <c>block-owner</c>, which a reseller may not run at all. Keeping the
    /// reseller vocabulary its own lets the parser refuse those four by name without the admin
    /// enum having to grow a "refused" member or the service having to remember which members
    /// are out of bounds.
    /// </remarks>
    public enum ResellerBulkAction
    {
        /// <summary>Extend every selected row from its end by its plan's duration, charging per row.</summary>
        Prolong,

        /// <summary>Attach one preferred server to every selected row.</summary>
        ChangeServer,

        /// <summary>Clear the preferred server of every selected row.</summary>
        ClearServer,

        /// <summary>Clear the playlist id of every selected row. Already empty succeeds.</summary>
        DeletePlaylist,

        /// <summary>Clear the MAG MAC of every selected row. Already empty succeeds.</summary>
        DeleteMag,

        /// <summary>Clear the Enigma2 MAC of every selected row. Already empty succeeds.</summary>
        DeleteEnigma2
    }
}
