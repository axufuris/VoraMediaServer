using System.Buffers.Binary;
using System.Text;
using FluentAssertions;
using Vora.Application.Streaming;
using Xunit;

namespace Vora.Application.Tests.Streaming;

public class FragmentedMp4InitTests
{
    private static readonly DolbyVisionConfiguration Profile81 = new(8, 6, 1);
    private static readonly DolbyVisionConfiguration Profile5 = new(5, 6, 0);

    [Fact]
    public void A_profile_8_record_goes_into_the_HEVC_sample_entry_as_dvvC_and_every_parent_grows_by_it()
    {
        var init = Init("hvc1");

        var patched = FragmentedMp4Init.WithDolbyVision(init, Profile81);

        patched.Should().NotBeNull();
        patched!.Length.Should().Be(init.Length + DolbyVisionConfiguration.BoxLength);
        foreach (var name in new[] { "moov", "trak", "mdia", "minf", "stbl", "stsd", "hvc1" })
        {
            SizeOf(patched, name).Should().Be(SizeOf(init, name) + DolbyVisionConfiguration.BoxLength, name);
        }
        SizeOf(patched, "ftyp").Should().Be(SizeOf(init, "ftyp"));

        var box = patched.AsSpan(IndexOf(patched, "dvvC") - 4, DolbyVisionConfiguration.BoxLength).ToArray();
        box.Should().Equal(Profile81.Box());
        IndexOf(patched, "dvvC").Should().BeGreaterThan(IndexOf(patched, "hvcC"), "the record sits after the HEVC configuration, inside the sample entry");
    }

    [Fact]
    public void The_record_carries_profile_level_layers_and_the_picture_underneath()
    {
        var box = new DolbyVisionConfiguration(8, 6, 1).Box();

        Encoding.ASCII.GetString(box, 4, 4).Should().Be("dvvC");
        box[8].Should().Be(1);
        box[9].Should().Be(0);
        int bits = box[10] << 8 | box[11];
        (bits >> 9).Should().Be(8);
        ((bits >> 3) & 0x3F).Should().Be(6);
        ((bits >> 2) & 1).Should().Be(1, "the RPU is present");
        ((bits >> 1) & 1).Should().Be(0, "no enhancement layer");
        (bits & 1).Should().Be(1, "the base layer is present");
        (box[12] >> 4).Should().Be(1);
        box.Skip(13).Should().OnlyContain(b => b == 0);
    }

    [Fact]
    public void Profile_5_has_no_picture_underneath_so_its_entry_becomes_dvh1_with_a_dvcC()
    {
        var patched = FragmentedMp4Init.WithDolbyVision(Init("hvc1"), Profile5);

        patched.Should().NotBeNull();
        IndexOf(patched!, "dvh1").Should().BePositive();
        IndexOf(patched!, "hvc1").Should().Be(-1);
        IndexOf(patched!, "dvcC").Should().BePositive();
    }

    [Fact]
    public void An_init_segment_already_marked_as_Dolby_Vision_is_left_alone()
    {
        var once = FragmentedMp4Init.WithDolbyVision(Init("hvc1"), Profile81)!;

        FragmentedMp4Init.WithDolbyVision(once, Profile81).Should().BeNull();
    }

    [Fact]
    public void An_init_segment_with_no_HEVC_entry_is_not_patched()
    {
        FragmentedMp4Init.WithDolbyVision(Init("avc1"), Profile81).Should().BeNull();
    }

    [Fact]
    public void The_HEVC_codec_name_comes_from_the_hvcC_record()
    {
        FragmentedMp4Init.HevcCodecString(Init("hvc1")).Should().Be("hvc1.2.4.L153.B0");
    }

    [Fact]
    public void A_profile_8_1_master_names_HEVC_and_adds_Dolby_Vision_as_a_supplemental_codec()
    {
        var playlist = HlsMasterPlaylist.DolbyVision("id.m3u8", "hvc1.2.4.L153.B0", Profile81, "ec-3", 40000, 3840, 2160);

        playlist.Should().Be(
            "#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-INDEPENDENT-SEGMENTS\n" +
            "#EXT-X-STREAM-INF:BANDWIDTH=40000000,CODECS=\"hvc1.2.4.L153.B0,ec-3\",SUPPLEMENTAL-CODECS=\"dvh1.08.06/db1p\",RESOLUTION=3840x2160,VIDEO-RANGE=PQ\n" +
            "id.m3u8\n");
    }

    [Fact]
    public void A_profile_5_master_names_Dolby_Vision_itself()
    {
        var playlist = HlsMasterPlaylist.DolbyVision("id.m3u8", "hvc1.2.4.L153.B0", Profile5, "mp4a.40.2", 20000, 0, 0);

        playlist.Should().Contain("CODECS=\"dvh1.05.06,mp4a.40.2\"").And.Contain("VIDEO-RANGE=PQ").And.NotContain("SUPPLEMENTAL-CODECS").And.NotContain("RESOLUTION");
    }

    [Theory]
    [InlineData(4, "dvh1.08.06/db4h", "HLG")]
    [InlineData(2, "dvh1.08.06/db2g", "SDR")]
    public void Profile_8_with_another_picture_underneath_names_its_brand_and_range(int compatibility, string supplemental, string range)
    {
        var playlist = HlsMasterPlaylist.DolbyVision("id.m3u8", "hvc1.2.4.L153.B0", new DolbyVisionConfiguration(8, 6, compatibility), "ac-3", 20000, 1920, 1080);

        playlist.Should().Contain($"SUPPLEMENTAL-CODECS=\"{supplemental}\"").And.Contain($"VIDEO-RANGE={range}");
    }

    [Theory]
    [InlineData("eac3", "ec-3")]
    [InlineData("ac3", "ac-3")]
    [InlineData("AAC", "mp4a.40.2")]
    [InlineData("flac", "fLaC")]
    [InlineData("truehd", null)]
    public void Audio_codecs_have_their_HLS_names(string codec, string? expected)
    {
        HlsMasterPlaylist.AudioCodecString(codec).Should().Be(expected);
    }

    private static byte[] Init(string entry)
    {
        var hvcC = new byte[23];
        hvcC[0] = 1;
        hvcC[1] = 0x02;
        BinaryPrimitives.WriteUInt32BigEndian(hvcC.AsSpan(2), 0x20000000);
        hvcC[6] = 0xB0;
        hvcC[12] = 153;
        var sampleEntry = Box(entry, [.. new byte[78], .. Box("hvcC", hvcC), .. Box("pasp", new byte[8])]);
        var stsd = Box("stsd", [0, 0, 0, 0, 0, 0, 0, 1, .. sampleEntry]);
        var stbl = Box("stbl", [.. stsd, .. Box("stts", new byte[8])]);
        var moov = Box("moov", [.. Box("mvhd", new byte[100]), .. Box("trak", [.. Box("tkhd", new byte[84]), .. Box("mdia", [.. Box("mdhd", new byte[24]), .. Box("minf", stbl)])])]);
        return [.. Box("ftyp", Encoding.ASCII.GetBytes("iso5\0\0\0\u0001iso5iso6mp41")), .. moov];
    }

    private static byte[] Box(string type, byte[] payload)
    {
        var box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }

    private static int IndexOf(byte[] data, string type) => data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(type));

    private static int SizeOf(byte[] data, string type) => (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(IndexOf(data, type) - 4));
}
