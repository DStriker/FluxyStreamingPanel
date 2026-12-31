using Fluxy.Core.Transcoding.Enums;

namespace Fluxy.Core.Transcoding.Utils
{
    /// <summary>
    /// The single wire-name table for the transcoding profile enums: ffmpeg's lowercase names,
    /// used for both request parsing and response spelling.
    /// </summary>
    /// <remarks>
    /// The table lives in Core so the API parser and the server-side ffmpeg argument builder
    /// read one spelling set instead of keeping two in step. Parsing accepts any case; naming
    /// answers the lowercase wire name.
    /// </remarks>
    public static class TranscodingProfileWireNames
    {
        private static readonly IReadOnlyDictionary<string, VideoCodec> VideoCodecs =
            new Dictionary<string, VideoCodec>(StringComparer.OrdinalIgnoreCase)
            {
                ["copy"] = VideoCodec.Copy,
                ["libx264"] = VideoCodec.Libx264,
                ["libx265"] = VideoCodec.Libx265,
                ["libvpx"] = VideoCodec.Libvpx,
                ["libvpx-vp9"] = VideoCodec.LibvpxVp9,
                ["libaom-av1"] = VideoCodec.LibaomAv1,
                ["libsvtav1"] = VideoCodec.LibsvtAv1,
                ["librav1e"] = VideoCodec.Librav1e,
                ["mpeg4"] = VideoCodec.Mpeg4,
                ["msmpeg4v2"] = VideoCodec.Msmpeg4V2,
                ["msmpeg4"] = VideoCodec.Msmpeg4,
                ["libtheora"] = VideoCodec.Libtheora,
                ["libxvid"] = VideoCodec.Libxvid,
                ["h264_nvenc"] = VideoCodec.H264Nvenc,
                ["hevc_nvenc"] = VideoCodec.HevcNvenc,
                ["av1_nvenc"] = VideoCodec.Av1Nvenc,
                ["h264_qsv"] = VideoCodec.H264Qsv,
                ["hevc_qsv"] = VideoCodec.HevcQsv,
                ["av1_qsv"] = VideoCodec.Av1Qsv,
                ["h264_vaapi"] = VideoCodec.H264Vaapi,
                ["hevc_vaapi"] = VideoCodec.HevcVaapi,
                ["av1_vaapi"] = VideoCodec.Av1Vaapi,
                ["h264_amf"] = VideoCodec.H264Amf,
                ["hevc_amf"] = VideoCodec.HevcAmf,
                ["av1_amf"] = VideoCodec.Av1Amf,
                ["h264_videotoolbox"] = VideoCodec.H264Videotoolbox,
                ["hevc_videotoolbox"] = VideoCodec.HevcVideotoolbox,
                ["prores"] = VideoCodec.Prores,
                ["mjpeg"] = VideoCodec.Mjpeg,
                ["dnxhd"] = VideoCodec.Dnxhd,
                ["ffv1"] = VideoCodec.Ffv1,
                ["huffyuv"] = VideoCodec.Huffyuv,
                ["wmv2"] = VideoCodec.Wmv2,
                ["rawvideo"] = VideoCodec.Rawvideo
            };

        private static readonly IReadOnlyDictionary<string, AudioCodec> AudioCodecs =
            new Dictionary<string, AudioCodec>(StringComparer.OrdinalIgnoreCase)
            {
                ["copy"] = AudioCodec.Copy,
                ["aac"] = AudioCodec.Aac,
                ["libmp3lame"] = AudioCodec.Libmp3lame,
                ["libopus"] = AudioCodec.Libopus,
                ["libvorbis"] = AudioCodec.Libvorbis,
                ["ac3"] = AudioCodec.Ac3,
                ["eac3"] = AudioCodec.Eac3,
                ["mp2"] = AudioCodec.Mp2,
                ["alac"] = AudioCodec.Alac,
                ["flac"] = AudioCodec.Flac,
                ["pcm_s16le"] = AudioCodec.PcmS16Le,
                ["pcm_s24le"] = AudioCodec.PcmS24Le,
                ["pcm_alaw"] = AudioCodec.PcmAlaw,
                ["pcm_mulaw"] = AudioCodec.PcmMulaw,
                ["wmav2"] = AudioCodec.Wmav2,
                ["libopencore_amrnb"] = AudioCodec.LibopencoreAmrnb,
                ["libvo_amrwbenc"] = AudioCodec.LibvoAmrwbenc,
                ["dca"] = AudioCodec.Dca,
                ["truehd"] = AudioCodec.Truehd,
                ["libmpegh"] = AudioCodec.Libmpegh,
                ["libspeex"] = AudioCodec.Libspeex,
                ["libfdk_aac"] = AudioCodec.LibfdkAac,
                ["mp3"] = AudioCodec.Mp3,
                ["ac4"] = AudioCodec.Ac4,
                ["opus"] = AudioCodec.Opus,
                ["mp1"] = AudioCodec.Mp1,
                ["aac_at"] = AudioCodec.AacAt
            };

        private static readonly IReadOnlyDictionary<string, TranscodingPreset> Presets =
            new Dictionary<string, TranscodingPreset>(StringComparer.OrdinalIgnoreCase)
            {
                ["default"] = TranscodingPreset.Default,
                ["ultrafast"] = TranscodingPreset.Ultrafast,
                ["superfast"] = TranscodingPreset.Superfast,
                ["veryfast"] = TranscodingPreset.Veryfast,
                ["faster"] = TranscodingPreset.Faster,
                ["fast"] = TranscodingPreset.Fast,
                ["medium"] = TranscodingPreset.Medium,
                ["slow"] = TranscodingPreset.Slow,
                ["slower"] = TranscodingPreset.Slower,
                ["veryslow"] = TranscodingPreset.Veryslow
            };

        private static readonly IReadOnlyDictionary<string, VideoProfile> Profiles =
            new Dictionary<string, VideoProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["none"] = VideoProfile.None,
                ["baseline3.0"] = VideoProfile.Baseline30,
                ["baseline3.1"] = VideoProfile.Baseline31,
                ["main3.1"] = VideoProfile.Main31,
                ["main4.0"] = VideoProfile.Main40,
                ["high4.0"] = VideoProfile.High40,
                ["high4.1"] = VideoProfile.High41,
                ["high4.2"] = VideoProfile.High42
            };

        /// <summary>Video codec names as the API reads and writes them, in enum order.</summary>
        public static IReadOnlyList<string> VideoCodecNames { get; } =
            Enum.GetValues<VideoCodec>().Select(NameOf).ToArray();

        /// <summary>Audio codec names as the API reads and writes them, in enum order.</summary>
        public static IReadOnlyList<string> AudioCodecNames { get; } =
            Enum.GetValues<AudioCodec>().Select(NameOf).ToArray();

        /// <summary>Preset names as the API reads and writes them, in enum order.</summary>
        public static IReadOnlyList<string> PresetNames { get; } =
            Enum.GetValues<TranscodingPreset>().Select(NameOf).ToArray();

        /// <summary>Video profile names as the API reads and writes them, in enum order.</summary>
        public static IReadOnlyList<string> VideoProfileNames { get; } =
            Enum.GetValues<VideoProfile>().Select(profile => NameOf(Profiles, profile)).ToArray();

        /// <summary>Turns text into the video codec it names, or null when it names none.</summary>
        /// <param name="value">Value from a JSON body.</param>
        public static VideoCodec? ParseVideoCodec(string? value) => Parse(VideoCodecs, value);

        /// <summary>Turns text into the audio codec it names, or null when it names none.</summary>
        /// <param name="value">Value from a JSON body.</param>
        public static AudioCodec? ParseAudioCodec(string? value) => Parse(AudioCodecs, value);

        /// <summary>Turns text into the preset it names, or null when it names none.</summary>
        /// <param name="value">Value from a JSON body.</param>
        public static TranscodingPreset? ParsePreset(string? value) => Parse(Presets, value);

        /// <summary>Turns text into the video profile it names, or null when it names none.</summary>
        /// <param name="value">Value from a JSON body.</param>
        public static VideoProfile? ParseVideoProfile(string? value) => Parse(Profiles, value);

        /// <summary>The name a video codec is reported under.</summary>
        /// <param name="codec">Codec to name.</param>
        public static string NameOf(VideoCodec codec) => NameOf(VideoCodecs, codec);

        /// <summary>The name an audio codec is reported under.</summary>
        /// <param name="codec">Codec to name.</param>
        public static string NameOf(AudioCodec codec) => NameOf(AudioCodecs, codec);

        /// <summary>The name a preset is reported under.</summary>
        /// <param name="preset">Preset to name.</param>
        public static string NameOf(TranscodingPreset preset) => NameOf(Presets, preset);

        /// <summary>The name a video profile is reported under, or null for none.</summary>
        /// <param name="profile">Profile to name.</param>
        public static string? NameOf(VideoProfile? profile)
            => profile is null ? null : NameOf(Profiles, profile.Value);

        /// <summary>FFmpeg video codec wire name, or null for the "no flag" sentinel.</summary>
        /// <param name="codec">Stored codec.</param>
        public static string? FfmpegVideoCodec(VideoCodec codec)
            => codec is VideoCodec.Copy ? null : NameOf(codec);

        /// <summary>FFmpeg audio codec wire name, or null for the "no flag" sentinel.</summary>
        /// <param name="codec">Stored codec.</param>
        public static string? FfmpegAudioCodec(AudioCodec codec)
            => codec is AudioCodec.Copy ? null : NameOf(codec);

        /// <summary>FFmpeg preset wire name, or null for the "no flag" sentinel.</summary>
        /// <param name="preset">Stored preset.</param>
        public static string? FfmpegPreset(TranscodingPreset preset)
            => preset is TranscodingPreset.Default ? null : NameOf(preset);

        /// <summary>FFmpeg video profile wire name, or null for none.</summary>
        /// <param name="profile">Stored profile.</param>
        public static string? FfmpegVideoProfile(VideoProfile? profile)
            => profile is null or VideoProfile.None ? null : NameOf(profile);

        private static TEnum? Parse<TEnum>(
            IReadOnlyDictionary<string, TEnum> table,
            string? value)
            where TEnum : struct, Enum
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            return table.TryGetValue(value.Trim(), out var member) ? member : null;
        }

        private static string NameOf<TEnum>(
            IReadOnlyDictionary<string, TEnum> table,
            TEnum member)
            where TEnum : struct, Enum
        {
            foreach (var entry in table)
            {
                if (EqualityComparer<TEnum>.Default.Equals(entry.Value, member))
                {
                    return entry.Key;
                }
            }

            throw new ArgumentOutOfRangeException(
                nameof(member),
                member,
                "No wire name is defined for that member.");
        }
    }
}
