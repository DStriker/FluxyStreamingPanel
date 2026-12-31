using Fluxy.Core.Transcoding.Enums;
using Fluxy.Core.Transcoding.Utils;

namespace Fluxy.API.Controllers.Support
{
    /// <summary>
    /// Delegates the API's transcoding-profile text parsing to the single Core wire-name table.
    /// </summary>
    internal static class TranscodingProfileTextParser
    {
        /// <summary>Video codec names as the API reads and writes them.</summary>
        public static IReadOnlyList<string> VideoCodecNames => TranscodingProfileWireNames.VideoCodecNames;

        /// <summary>Audio codec names as the API reads and writes them.</summary>
        public static IReadOnlyList<string> AudioCodecNames => TranscodingProfileWireNames.AudioCodecNames;

        /// <summary>Preset names as the API reads and writes them.</summary>
        public static IReadOnlyList<string> PresetNames => TranscodingProfileWireNames.PresetNames;

        /// <summary>Video profile names as the API reads and writes them.</summary>
        public static IReadOnlyList<string> VideoProfileNames => TranscodingProfileWireNames.VideoProfileNames;

        /// <summary>Turns text into the video codec it names, or null when it names none.</summary>
        public static VideoCodec? ParseVideoCodec(string? value) => TranscodingProfileWireNames.ParseVideoCodec(value);

        /// <summary>Turns text into the audio codec it names, or null when it names none.</summary>
        public static AudioCodec? ParseAudioCodec(string? value) => TranscodingProfileWireNames.ParseAudioCodec(value);

        /// <summary>Turns text into the preset it names, or null when it names none.</summary>
        public static TranscodingPreset? ParsePreset(string? value) => TranscodingProfileWireNames.ParsePreset(value);

        /// <summary>Turns text into the video profile it names, or null when it names none.</summary>
        public static VideoProfile? ParseVideoProfile(string? value) => TranscodingProfileWireNames.ParseVideoProfile(value);

        /// <summary>The name a video codec is reported under.</summary>
        public static string NameOf(VideoCodec codec) => TranscodingProfileWireNames.NameOf(codec);

        /// <summary>The name an audio codec is reported under.</summary>
        public static string NameOf(AudioCodec codec) => TranscodingProfileWireNames.NameOf(codec);

        /// <summary>The name a preset is reported under.</summary>
        public static string NameOf(TranscodingPreset preset) => TranscodingProfileWireNames.NameOf(preset);

        /// <summary>The name a video profile is reported under.</summary>
        public static string? NameOf(VideoProfile? profile) => TranscodingProfileWireNames.NameOf(profile);

        /// <summary>The sentence a video codec that names nothing gets.</summary>
        public static string VideoCodecHint =>
            "The video codec must be one of: " + string.Join(", ", VideoCodecNames) + ".";

        /// <summary>The sentence an audio codec that names nothing gets.</summary>
        public static string AudioCodecHint =>
            "The audio codec must be one of: " + string.Join(", ", AudioCodecNames) + ".";

        /// <summary>The sentence a preset that names nothing gets.</summary>
        public static string PresetHint =>
            "The preset must be one of: " + string.Join(", ", PresetNames) + ".";

        /// <summary>The sentence a video profile that names nothing gets.</summary>
        public static string VideoProfileHint =>
            "The video profile must be one of: " + string.Join(", ", VideoProfileNames) + ".";
    }
}
