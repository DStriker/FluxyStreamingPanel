using Fluxy.Application.Streaming.Utils;
using Fluxy.Core.Transcoding.Enums;
using Fluxy.Core.Transcoding.Models;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Vod.Enums;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class FfmpegArgumentBuilderTests
    {
        private static TranscodingProfile Profile(
            VideoCodec video = VideoCodec.Copy,
            AudioCodec audio = AudioCodec.Copy,
            TranscodingPreset preset = TranscodingPreset.Default,
            VideoProfile? videoProfile = null) => new()
        {
            Id = Guid.NewGuid(),
            Name = "P",
            VideoCodec = video,
            AudioCodec = audio,
            Preset = preset,
            VideoProfile = videoProfile,
            CreatedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch
        };

        private static StreamingOptions Options() => new();

        private static void AssertSequence(IReadOnlyList<string> args, params string[] sequence)
        {
            var index = 0;

            for (var i = 0; i < args.Count && index < sequence.Length; i++)
            {
                if (args[i] == sequence[index])
                {
                    index++;
                }
            }

            Assert.Equal(sequence.Length, index);
        }

        [Fact]
        public void FullProfileMapsEveryOptionAndOverlayFiltersIntoOneGraph()
        {
            var profile = Profile(VideoCodec.Libx264, AudioCodec.Aac, TranscodingPreset.Fast, VideoProfile.High40) with
            {
                VideoBitrateAvg = 3000,
                AudioBitrateAvg = 128,
                MinBitrateTolerance = 1000,
                MaxBitrateTolerance = 5000,
                BufferSize = 6000,
                Crf = 23,
                Width = 1280,
                Height = -1,
                AspectRatio = "16:9",
                Framerate = 25.5m,
                AudioSampleRate = 48000,
                AudioChannels = 2,
                Threads = 4,
                LogoUrl = "https://cdn.example/logo.png",
                RedactionX = 10,
                RedactionY = 20,
                RedactionWidth = 100,
                RedactionHeight = 50
            };
            var restream = new RestreamInput
            {
                UserAgent = "UA/1",
                Proxy = "http://proxy:8080",
                Cookies = "a=b",
                Headers = "X-One: 1\nX-Two: 2\nbadline\nX-CR: a\rb"
            };
            var hls = "/tmp/out/hls";

            var args = FfmpegArgumentBuilder.BuildPermanentHls(
                "https://cdn.example/live.ts",
                profile,
                restream,
                hls,
                Options());

            AssertSequence(args, "-hide_banner", "-nostdin", "-loglevel", "warning");
            AssertSequence(args, "-user_agent", "UA/1", "-http_proxy", "http://proxy:8080", "-cookies", "a=b");
            Assert.Contains("-headers", args);
            var headers = args[args.ToList().IndexOf("-headers") + 1];
            Assert.Contains("X-One: 1\r\nX-Two: 2", headers);
            Assert.DoesNotContain("badline", headers);
            AssertSequence(args, "-i", "https://cdn.example/live.ts", "-i", "https://cdn.example/logo.png");
            AssertSequence(args, "-c:v", "libx264", "-c:a", "aac", "-preset", "fast", "-profile:v", "high4.0");
            AssertSequence(args, "-b:v", "3000k", "-b:a", "128k", "-minrate", "1000k", "-maxrate", "5000k", "-bufsize", "6000k", "-crf", "23");
            AssertSequence(args, "-r", "25.5", "-ar", "48000", "-ac", "2", "-threads", "4", "-aspect", "16:9");
            var graph = args[args.ToList().IndexOf("-filter_complex") + 1];
            Assert.Contains("scale=1280:-1", graph);
            Assert.Contains("drawbox=x=10:y=20:w=100:h=50:color=black@1.0:t=fill", graph);
            Assert.Contains("overlay=0:0[vout]", graph);
            AssertSequence(args, "-map", "[vout]", "-map", "0:a?");
            AssertSequence(args, "-f", "hls", "-hls_segment_type", "mpegts", "-hls_time", "4", "-hls_list_size", "10", "-hls_flags", "delete_segments");
            AssertSequence(args, "-hls_segment_filename", Path.Combine(hls, "seg_%06d.ts"), "-y", Path.Combine(hls, "index.m3u8"));
        }

        [Fact]
        public void AllInputsPrecedeOutputOnlyOptionsWhenLogoIsPresent()
        {
            var profile = Profile(VideoCodec.Libx264, AudioCodec.Aac, TranscodingPreset.Fast) with
            {
                VideoBitrateAvg = 3000,
                Width = 1280,
                Framerate = 25m,
                AudioSampleRate = 48000,
                AudioChannels = 2,
                Threads = 2,
                AspectRatio = "16:9",
                Crf = 23,
                LogoUrl = "https://cdn.example/logo.png"
            };

            var args = FfmpegArgumentBuilder.BuildPermanentHls(
                "https://cdn.example/live.ts",
                profile,
                RestreamInput.Empty,
                "/tmp/hls",
                Options());
            var list = args.ToList();
            var inputIndices = list
                .Select((value, index) => (value, index))
                .Where(pair => pair.value == "-i")
                .Select(pair => pair.index)
                .ToList();
            Assert.Equal(2, inputIndices.Count);

            var secondInput = inputIndices[1];
            Assert.Equal("https://cdn.example/logo.png", list[secondInput + 1]);

            foreach (var flag in new[] { "-c:v", "-c:a", "-preset", "-b:v", "-crf", "-r", "-ar", "-ac", "-threads", "-aspect", "-filter_complex", "-map", "-f" })
            {
                var flagIndex = list.IndexOf(flag);
                Assert.True(flagIndex > secondInput, $"{flag} must follow the logo input");
            }
        }

        [Fact]
        public void CopyDefaultAndNullSentinelsEmitNoFlagsAndMapsAreOptional()
        {
            var args = FfmpegArgumentBuilder.BuildPermanentHls(
                "rtsp://camera.example/stream",
                Profile(videoProfile: VideoProfile.None),
                RestreamInput.Empty,
                "/tmp/hls",
                Options());

            Assert.DoesNotContain("-c:v", args);
            Assert.DoesNotContain("-c:a", args);
            Assert.DoesNotContain("-preset", args);
            Assert.DoesNotContain("-profile:v", args);
            Assert.DoesNotContain("-vf", args);
            Assert.DoesNotContain("-filter_complex", args);
            AssertSequence(args, "-map", "0:v?", "-map", "0:a?");
        }

        [Fact]
        public void NullProfileEmitsOnlyGlobalInputMapsAndHlsFlags()
        {
            var args = FfmpegArgumentBuilder.BuildPermanentHls(
                "https://cdn.example/a.ts",
                null,
                RestreamInput.Empty,
                "/tmp/hls",
                Options());

            Assert.DoesNotContain("-c:v", args);
            Assert.DoesNotContain("-vf", args);
            AssertSequence(args, "-i", "https://cdn.example/a.ts", "-map", "0:v?", "-map", "0:a?", "-f", "hls");
        }

        [Fact]
        public void ScaleAndRedactionWithoutLogoUseOneVideoFilterChain()
        {
            var profile = Profile() with
            {
                Width = null,
                Height = 720,
                RedactionX = 1,
                RedactionY = 2,
                RedactionWidth = 3,
                RedactionHeight = 4
            };
            var args = FfmpegArgumentBuilder.BuildPermanentHls("https://cdn/x", profile, RestreamInput.Empty, "/tmp/hls", Options());
            var filter = args[args.ToList().IndexOf("-vf") + 1];
            Assert.Equal(
                "scale=-1:720,drawbox=x=1:y=2:w=3:h=4:color=black@1.0:t=fill",
                filter);
        }

        [Fact]
        public void PlaylistBuildUsesLoopingConcatInput()
        {
            var args = FfmpegArgumentBuilder.BuildPlaylistHls(
                "/streams/x/playlist.txt",
                Profile(),
                RestreamInput.Empty,
                "/tmp/hls",
                Options());

            AssertSequence(
                args,
                "-f", "concat", "-safe", "0", "-stream_loop", "-1", "-i", "/streams/x/playlist.txt",
                "-map", "0:v?", "-map", "0:a?", "-f", "hls");
        }

        [Theory]
        [InlineData(VodTranscodeFormat.Mp4, "mp4", "mp4")]
        [InlineData(VodTranscodeFormat.Avi, "avi", "avi")]
        [InlineData(VodTranscodeFormat.Mkv, "mkv", "matroska")]
        [InlineData(VodTranscodeFormat.Mpg, "mpg", "mpeg")]
        [InlineData(VodTranscodeFormat.Flv, "flv", "flv")]
        public void TranscodeBuildUsesAgreeingMuxerAndExtension(
            VodTranscodeFormat format,
            string extension,
            string muxer)
        {
            Assert.Equal(extension, FfmpegArgumentBuilder.ExtensionOf(format));
            Assert.Equal(muxer, FfmpegArgumentBuilder.MuxerOf(format));

            var output = Path.Combine("/tmp/run", $"output.{extension}");
            var args = FfmpegArgumentBuilder.BuildTranscode(
                null,
                "/tmp/run/source.bin",
                output,
                format);

            AssertSequence(args, "-i", "/tmp/run/source.bin", "-map", "0:v?", "-map", "0:a?", "-f", muxer, "-y", output);
        }

        [Fact]
        public void RestreamValuesWithControlCharactersAreOmitted()
        {
            var args = FfmpegArgumentBuilder.BuildPermanentHls(
                "https://cdn/x",
                null,
                new RestreamInput
                {
                    UserAgent = "bad\r\nInjected: yes",
                    Proxy = "bad\0",
                    Cookies = "ok=1"
                },
                "/tmp/hls",
                Options());

            Assert.DoesNotContain("-user_agent", args);
            Assert.DoesNotContain("-http_proxy", args);
            AssertSequence(args, "-cookies", "ok=1");
        }
    }
}
