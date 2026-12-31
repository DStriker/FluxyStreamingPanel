using Fluxy.Core.Transcoding.Enums;
using Fluxy.Core.Transcoding.Utils;

namespace Fluxy.UnitTests.Transcoding
{
    public sealed class TranscodingProfileWireNamesTests
    {
        [Fact]
        public void OptionListsKeepTheDocumentedWireNamesAndOrder()
        {
            Assert.Equal(
                ["copy", "libx264", "libx265", "libvpx", "libvpx-vp9", "libaom-av1", "libsvtav1", "librav1e", "mpeg4", "msmpeg4v2", "msmpeg4", "libtheora", "libxvid", "h264_nvenc", "hevc_nvenc", "av1_nvenc", "h264_qsv", "hevc_qsv", "av1_qsv", "h264_vaapi", "hevc_vaapi", "av1_vaapi", "h264_amf", "hevc_amf", "av1_amf", "h264_videotoolbox", "hevc_videotoolbox", "prores", "mjpeg", "dnxhd", "ffv1", "huffyuv", "wmv2", "rawvideo"],
                TranscodingProfileWireNames.VideoCodecNames);
            Assert.Equal(
                ["copy", "aac", "libmp3lame", "libopus", "libvorbis", "ac3", "eac3", "mp2", "alac", "flac", "pcm_s16le", "pcm_s24le", "pcm_alaw", "pcm_mulaw", "wmav2", "libopencore_amrnb", "libvo_amrwbenc", "dca", "truehd", "libmpegh", "libspeex", "libfdk_aac", "mp3", "ac4", "opus", "mp1", "aac_at"],
                TranscodingProfileWireNames.AudioCodecNames);
            Assert.Equal(
                ["default", "ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow"],
                TranscodingProfileWireNames.PresetNames);
            Assert.Equal(
                ["none", "baseline3.0", "baseline3.1", "main3.1", "main4.0", "high4.0", "high4.1", "high4.2"],
                TranscodingProfileWireNames.VideoProfileNames);
        }

        [Fact]
        public void EveryMemberRoundTripsAndCaseIsIgnoredWhenParsing()
        {
            foreach (var codec in Enum.GetValues<VideoCodec>())
            {
                Assert.Equal(codec, TranscodingProfileWireNames.ParseVideoCodec(
                    TranscodingProfileWireNames.NameOf(codec).ToUpperInvariant()));
            }

            foreach (var codec in Enum.GetValues<AudioCodec>())
            {
                Assert.Equal(codec, TranscodingProfileWireNames.ParseAudioCodec(
                    TranscodingProfileWireNames.NameOf(codec).ToUpperInvariant()));
            }

            foreach (var preset in Enum.GetValues<TranscodingPreset>())
            {
                Assert.Equal(preset, TranscodingProfileWireNames.ParsePreset(
                    TranscodingProfileWireNames.NameOf(preset)));
            }

            foreach (var profile in Enum.GetValues<VideoProfile>())
            {
                Assert.Equal(profile, TranscodingProfileWireNames.ParseVideoProfile(
                    TranscodingProfileWireNames.NameOf(profile)));
            }

            Assert.Null(TranscodingProfileWireNames.ParseVideoCodec("no-such-codec"));
            Assert.Null(TranscodingProfileWireNames.ParseVideoCodec("  "));
        }

        [Fact]
        public void CopyDefaultAndNoneAreTheNoFlagSentinels()
        {
            Assert.Null(TranscodingProfileWireNames.FfmpegVideoCodec(VideoCodec.Copy));
            Assert.Equal("libx264", TranscodingProfileWireNames.FfmpegVideoCodec(VideoCodec.Libx264));
            Assert.Null(TranscodingProfileWireNames.FfmpegAudioCodec(AudioCodec.Copy));
            Assert.Equal("aac", TranscodingProfileWireNames.FfmpegAudioCodec(AudioCodec.Aac));
            Assert.Null(TranscodingProfileWireNames.FfmpegPreset(TranscodingPreset.Default));
            Assert.Equal("fast", TranscodingProfileWireNames.FfmpegPreset(TranscodingPreset.Fast));
            Assert.Null(TranscodingProfileWireNames.FfmpegVideoProfile(null));
            Assert.Null(TranscodingProfileWireNames.FfmpegVideoProfile(VideoProfile.None));
            Assert.Equal("high4.0", TranscodingProfileWireNames.FfmpegVideoProfile(VideoProfile.High40));
        }
    }
}
