using Vora.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public class MuxerPathTests
{
    [Fact]
    public void Linux_hands_the_muxer_the_path_as_it_is()
    {
        MuxerPath.For("/transcode/_fmp4_x/segment%d.m4s", windows: false).Should().Be("/transcode/_fmp4_x/segment%d.m4s");
    }

    [Fact]
    public void Windows_hands_the_muxer_forward_slashes_so_it_writes_the_init_segment_beside_the_playlist()
    {
        MuxerPath.For(@"C:\ProgramData\Vora\transcode\_fmp4_x\index.m3u8", windows: true).Should().Be("C:/ProgramData/Vora/transcode/_fmp4_x/index.m3u8");
    }
}
