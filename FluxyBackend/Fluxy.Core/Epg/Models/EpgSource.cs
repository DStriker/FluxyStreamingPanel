namespace Fluxy.Core.Epg.Models
{
    /// <summary>
    /// Immutable business representation of one programme guide source: where a guide is
    /// fetched from, and how much of what it carries is kept.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two of the fields on this model are written by the system rather than by an operator.
    /// <see cref="LastEpgUpdatedAt"/> is stamped by whatever updates the guide, and
    /// <see cref="RawData"/> is the legacy column that may still hold a guide received before raw
    /// storage stopped. The refresher no longer writes it and each sweep clears it; the read side
    /// of the API answers with <see cref="ReadModels.EpgSourceView"/> so a page of twenty sources
    /// never carries legacy raw guides over the wire.
    /// </para>
    /// <para>
    /// The individual programmes a guide carries are <see cref="EpgData"/> rows filed under
    /// this source, created and deleted by the same updater. They are not children of this
    /// model in the usual aggregate sense - nothing here enumerates them - because no request
    /// reads a source and its whole schedule in one answer. Only programmes for configured
    /// service channels are stored.
    /// </para>
    /// </remarks>
    public sealed record EpgSource
    {
        /// <summary>Identifier of the source.</summary>
        public required Guid Id { get; init; }

        /// <summary>
        /// Display name, at most 200 characters, unique across the installation and compared
        /// case sensitively - the same rule the categories and the streams are held to.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Absolute http(s) address the guide is fetched from, at most
        /// <see cref="Utils.EpgSourceLimits.UrlMaxLength"/> characters.
        /// </summary>
        public required string Url { get; init; }

        /// <summary>
        /// How many days of programmes are kept for this source. At least
        /// <see cref="Utils.EpgSourceLimits.DaysKeepMin"/> and at most
        /// <see cref="Utils.EpgSourceLimits.DaysKeepMax"/>.
        /// </summary>
        public required int DaysKeep { get; init; }

        /// <summary>
        /// When the guide was last refreshed, or null when it never has been. Written by the
        /// update process; no endpoint in this pass changes it.
        /// </summary>
        public DateTimeOffset? LastEpgUpdatedAt { get; init; }

        /// <summary>
        /// Legacy column that once held the guide exactly as received, or null. The refresher no
        /// longer writes it; successful replacement sets it null and sweep cleanup clears old
        /// values. Never sent to a client.
        /// </summary>
        public string? RawData { get; init; }
    }
}
