namespace Fluxy.Core.Portal.Utils
{
    /// <summary>
    /// Fixed limits, wire constants and response sentences of the Stalker portal protocol.
    /// </summary>
    public static class PortalLimits
    {
        /// <summary>Page size of every paged portal list.</summary>
        public const int PageSize = 14;

        /// <summary>Length in characters of a canonical MAG MAC.</summary>
        public const int MacLength = 17;

        /// <summary>Longest configured STB device id (<c>subscriptions.stb_device_id</c>).</summary>
        public const int StbDeviceIdMaxLength = 128;

        /// <summary>Longest stored locale (<c>portal_device_settings.locale</c>).</summary>
        public const int LocaleMaxLength = 35;

        /// <summary>Longest stored device parental PIN (<c>portal_device_settings.parent_password</c>).</summary>
        public const int ParentPasswordMaxLength = 64;

        /// <summary>Smallest accepted volume value.</summary>
        public const int VolumeMin = 0;

        /// <summary>Largest accepted volume value.</summary>
        public const int VolumeMax = 100;

        /// <summary>Fixed <c>text/plain</c> body for authentication/token/MAC failures.</summary>
        public const string AuthorizationFailedText = "Authorization failed.";

        /// <summary>Fixed <c>text/plain</c> body for authenticated policy/STB denials.</summary>
        public const string AccessDeniedText = "Access denied.";

        /// <summary>Neutral refusal code for unknown portal resources and P0 guard refusals.</summary>
        public const string NotFoundCode = "portal_not_found";

        /// <summary>Neutral refusal sentence for unknown portal resources and P0 guard refusals.</summary>
        public const string NotFoundMessage = "The requested portal resource was not found.";

        /// <summary>Default device locale returned when no locale was stored.</summary>
        public const string DefaultLocale = "en_GB.utf8";

        /// <summary>Default <c>default_locale</c> profile field.</summary>
        public const string DefaultLocaleShort = "en_GB";

        /// <summary>Default <c>stb_lang</c> profile field.</summary>
        public const string DefaultStbLanguage = "en";

        /// <summary>Local unplayable-command error value inside the <c>js</c> envelope.</summary>
        public const string NothingToPlay = "nothing_to_play";
    }
}
