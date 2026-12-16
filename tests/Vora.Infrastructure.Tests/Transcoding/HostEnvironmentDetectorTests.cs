using Vora.Infrastructure.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public class HostEnvironmentDetectorTests
{
    [Theory]
    [InlineData("ffmpeg version 7.1.4-Jellyfin Copyright (c) 2000-2026 the FFmpeg developers", true)]
    [InlineData("ffmpeg version 8.1.3-Jellyfin Copyright (c) 2000-2026 the FFmpeg developers", true)]
    [InlineData("ffmpeg version 7.1.1-essentials_build-www.gyan.dev Copyright (c) 2000-2025 the FFmpeg developers", false)]
    [InlineData("ffmpeg version n7.1 Copyright (c) 2000-2024 the FFmpeg developers", false)]
    [InlineData("", false)]
    public void Only_jellyfin_builds_count_as_jellyfin_ffmpeg(string versionLine, bool jellyfin)
    {
        HostEnvironmentDetector.IsJellyfinBuild(versionLine).Should().Be(jellyfin);
    }
}
