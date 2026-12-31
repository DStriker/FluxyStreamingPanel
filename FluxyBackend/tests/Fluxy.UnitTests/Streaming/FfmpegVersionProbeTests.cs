using Fluxy.Application.Streaming.Utils;
using Fluxy.Core.Streaming.Enums;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class FfmpegVersionProbeTests
    {
        [Theory]
        [InlineData("ffmpeg version 9.1 Copyright (c) 2000-2026 the FFmpeg developers", true, "9.1")]
        [InlineData("ffmpeg version 9.1", true, "9.1")]
        [InlineData("ffmpeg version 9.1-full_build-http://example", true, "9.1-full_build-http://example")]
        [InlineData("ffmpeg version 9.1.", true, "9.1.")]
        [InlineData("ffmpeg version 9.2", false, "9.2")]
        [InlineData("ffmpeg version 7.1.1", false, "7.1.1")]
        [InlineData("ffmpeg version 9.10", false, "9.10")]
        [InlineData("not ffmpeg", false, null)]
        [InlineData("", false, null)]
        public void AcceptedLineIsExactlyNinePointOne(string line, bool accepted, string? detected)
        {
            Assert.Equal(accepted, FfmpegVersionProbe.IsAccepted(line));
            Assert.Equal(accepted, FfmpegVersionProbe.Classify(line).Reason == Fluxy.Core.Streaming.Enums.FfmpegAvailabilityReason.None);
            Assert.Equal(line.Length == 0 ? null : detected, FfmpegVersionProbe.ExtractDetectedVersion(line));
        }

        [Fact]
        public void MissingOrBlankLineIsProbeFailed()
        {
            var reason = FfmpegVersionProbe.Classify(null);
            Assert.Equal(Fluxy.Core.Streaming.Enums.FfmpegAvailabilityReason.ProbeFailed, reason.Reason);
            Assert.Null(reason.DetectedVersion);
        }

        [Fact]
        public void MismatchHasVersionMismatchReason()
        {
            var reason = FfmpegVersionProbe.Classify("ffmpeg version 8.0");
            Assert.Equal(Fluxy.Core.Streaming.Enums.FfmpegAvailabilityReason.VersionMismatch, reason.Reason);
            Assert.Equal("8.0", reason.DetectedVersion);
        }
    }
}
