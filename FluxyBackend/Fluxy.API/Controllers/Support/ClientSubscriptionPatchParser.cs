using System.Text.Json;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Utils;

namespace Fluxy.API.Controllers.Support
{
    /// <summary>
    /// Reads the raw top-level JSON properties of a client subscription PATCH into the bounded
    /// eight-field command, refusing every other property by canonical camelCase name.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The allowlist is checked against the exact, case-sensitive property names in the document:
    /// only <c>playlistId</c>, <c>magMac</c>, <c>enigma2Mac</c>, <c>ipWhitelist</c>,
    /// <c>userAgentWhitelist</c>, <c>preferredServerId</c>, <c>clearPreferredServer</c> and
    /// <c>isIspLock</c> are accepted. A case variant such as <c>PlaylistId</c> or
    /// <c>PLAYLISTID</c>, an unknown/immutable field, or a null-valued forbidden property is
    /// refused rather than model-bound, and exact duplicate allowed keys are refused instead of
    /// silently taking the last value.
    /// </para>
    /// <para>
    /// Errors are keyed by <see cref="ClientSubscriptionRules.CanonicalPatchFieldName"/>, and the
    /// dictionary is collision-safe: two spellings that normalize to one camelCase key produce
    /// one entry, never a duplicate-key exception.
    /// </para>
    /// </remarks>
    internal static class ClientSubscriptionPatchParser
    {
        /// <summary>Reads one raw JSON body into the client command and the field errors.</summary>
        /// <param name="body">The top-level JSON value.</param>
        /// <param name="errors">Map the refusals are recorded in.</param>
        public static ClientSubscriptionPatch Parse(
            JsonElement body,
            Dictionary<string, string[]> errors)
        {
            if (body.ValueKind is not JsonValueKind.Object)
            {
                AddError(errors, "body", ClientSubscriptionRules.BodyMustBeObjectRule);
                return new ClientSubscriptionPatch();
            }

            string? playlistId = null;
            string? magMac = null;
            string? enigma2Mac = null;
            IReadOnlyList<string>? ipWhitelist = null;
            IReadOnlyList<string>? userAgentWhitelist = null;
            Guid? preferredServerId = null;
            var clearPreferredServer = false;
            bool? isIspLock = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var property in body.EnumerateObject())
            {
                var name = property.Name;

                if (ClientSubscriptionRules.IsAllowedPatchField(name) is false)
                {
                    AddError(
                        errors,
                        ClientSubscriptionRules.CanonicalPatchFieldName(name),
                        ClientSubscriptionRules.ForbiddenPatchFieldRule);
                    continue;
                }

                if (seen.Add(name) is false)
                {
                    AddError(errors, name, ClientSubscriptionRules.DuplicatePatchFieldRule);
                    continue;
                }

                switch (name)
                {
                    case "playlistId":
                        playlistId = ReadNullableString(property.Value, name, errors);
                        break;

                    case "magMac":
                        magMac = ReadNullableString(property.Value, name, errors);
                        break;

                    case "enigma2Mac":
                        enigma2Mac = ReadNullableString(property.Value, name, errors);
                        break;

                    case "ipWhitelist":
                        ipWhitelist = ReadNullableStringList(property.Value, name, errors);
                        break;

                    case "userAgentWhitelist":
                        userAgentWhitelist = ReadNullableStringList(property.Value, name, errors);
                        break;

                    case "preferredServerId":
                        preferredServerId = ReadNullableServerId(property.Value, name, errors);
                        break;

                    case "clearPreferredServer":
                        clearPreferredServer = ReadOptionalBoolean(property.Value, name, errors);
                        break;

                    case "isIspLock":
                        isIspLock = ReadStrictBoolean(property.Value, name, errors);
                        break;
                }
            }

            return new ClientSubscriptionPatch
            {
                PlaylistId = playlistId,
                MagMac = magMac,
                Enigma2Mac = enigma2Mac,
                IpWhitelist = ipWhitelist,
                UserAgentWhitelist = userAgentWhitelist,
                PreferredServerId = preferredServerId,
                ClearPreferredServer = clearPreferredServer,
                IsIspLock = isIspLock
            };
        }

        private static void AddError(
            Dictionary<string, string[]> errors,
            string field,
            string[] rule)
        {
            if (!errors.ContainsKey(field))
            {
                errors[field] = rule;
            }
        }

        private static string? ReadNullableString(
            JsonElement value,
            string field,
            Dictionary<string, string[]> errors)
        {
            if (value.ValueKind is JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind is JsonValueKind.String)
            {
                return value.GetString();
            }

            AddError(errors, field, ClientSubscriptionRules.InvalidPatchFieldTypeRule);
            return null;
        }

        private static IReadOnlyList<string>? ReadNullableStringList(
            JsonElement value,
            string field,
            Dictionary<string, string[]> errors)
        {
            if (value.ValueKind is JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind is not JsonValueKind.Array)
            {
                AddError(errors, field, ClientSubscriptionRules.InvalidPatchFieldTypeRule);
                return null;
            }

            var entries = new List<string>();

            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind is not JsonValueKind.String)
                {
                    AddError(errors, field, ClientSubscriptionRules.InvalidPatchFieldTypeRule);
                    return null;
                }

                entries.Add(item.GetString()!);
            }

            return entries;
        }

        private static Guid? ReadNullableServerId(
            JsonElement value,
            string field,
            Dictionary<string, string[]> errors)
        {
            if (value.ValueKind is JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind is not JsonValueKind.String)
            {
                AddError(errors, field, ClientSubscriptionRules.InvalidPatchFieldTypeRule);
                return null;
            }

            var raw = value.GetString();

            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (Guid.TryParse(raw, out var parsed))
            {
                return parsed;
            }

            AddError(errors, field, ClientSubscriptionRules.IdentifierFormatRule);
            return null;
        }

        private static bool ReadOptionalBoolean(
            JsonElement value,
            string field,
            Dictionary<string, string[]> errors)
        {
            if (value.ValueKind is JsonValueKind.Null)
            {
                return false;
            }

            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return value.GetBoolean();
            }

            AddError(errors, field, ClientSubscriptionRules.InvalidPatchFieldTypeRule);
            return false;
        }

        private static bool? ReadStrictBoolean(
            JsonElement value,
            string field,
            Dictionary<string, string[]> errors)
        {
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return value.GetBoolean();
            }

            AddError(errors, field, ClientSubscriptionRules.InvalidPatchFieldTypeRule);
            return null;
        }
    }
}
