using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.API.Controllers.Support
{
    /// <summary>
    /// Turns the text of a reseller subscription query into the choices it names.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The mapping itself lives in <see cref="SubscriptionTextParser"/>, because the sort field,
    /// the order and the computed status are the same vocabulary the admin list reads and there is
    /// no reason for a second copy of it. What is added here is the one parameter the admin list
    /// does not take from the reseller side - an optional owner uuid - and the defaults the
    /// reseller screen opens on.
    /// </para>
    /// <para>
    /// A <c>creatorId</c> or <c>resellerId</c> is deliberately not a parameter of this parser: the
    /// subject is the token's and the route does not accept one, so a request that carries one is
    /// ignored rather than honoured.
    /// </para>
    /// </remarks>
    internal static class ResellerSubscriptionTextParser
    {
        /// <summary>The sentence a column that names nothing gets.</summary>
        public const string SortByHint = "The sort field must be one of: createdAt, expireAt.";

        /// <summary>The sentence a direction that names nothing gets.</summary>
        public const string SortOrderHint = "The sort order must be either asc or desc.";

        /// <summary>The sentence a status that names nothing gets.</summary>
        public const string StatusHint =
            "The status must be one of: active, trial, blocked, expired.";

        /// <summary>The sentence an identifier that is not a uuid gets.</summary>
        public const string IdentifierHint =
            "That value must be the identifier of the item it names, as a uuid.";

        /// <summary>Turns text into the subscription column it names, or null when it names none.</summary>
        /// <param name="value">Value from a query string.</param>
        public static SubscriptionSortField? ParseSortField(string? value)
            => SubscriptionTextParser.ParseSortField(value);

        /// <summary>Turns <c>asc</c> / <c>desc</c> into the subscription table's order.</summary>
        /// <param name="value">Value from a query string.</param>
        public static SubscriptionSortOrder? ParseSortOrder(string? value)
            => SubscriptionTextParser.ParseSortOrder(value);

        /// <summary>Turns text into the computed state it names, or null when it names none.</summary>
        /// <param name="value">Value from a query string.</param>
        public static SubscriptionStatus? ParseStatus(string? value)
            => SubscriptionTextParser.ParseStatus(value);

        /// <summary>Reads an optional uuid, recording a value that is not one.</summary>
        /// <param name="value">Value from a query string.</param>
        /// <param name="field">Query parameter name the refusal is recorded under.</param>
        /// <param name="errors">Map a malformed value is recorded in.</param>
        /// <returns>The parsed identifier, or null for a blank value or a malformed one.</returns>
        /// <remarks>
        /// A blank value is "not named", which is the same request as an absent parameter; a value
        /// that is present but malformed is refused rather than read as "not named", because a
        /// filter that silently widened would answer a request the caller did not make.
        /// </remarks>
        public static Guid? ParseIdentifier(
            string? value,
            string field,
            Dictionary<string, string[]> errors)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            if (Guid.TryParse(value, out var parsed))
            {
                return parsed;
            }

            errors[field] = [IdentifierHint];
            return null;
        }

        /// <summary>The name a client reads a computed state by: the lower-case member name.</summary>
        /// <param name="status">State to name.</param>
        public static string NameOf(SubscriptionStatus status)
            => SubscriptionTextParser.NameOf(status);

        /// <summary>The names a client reads a flag set by.</summary>
        /// <param name="formats">Formats to name.</param>
        public static IReadOnlyList<string> NameOf(SubscriptionOutputFormat formats)
            => SubscriptionTextParser.NameOf(formats);
    }
}
