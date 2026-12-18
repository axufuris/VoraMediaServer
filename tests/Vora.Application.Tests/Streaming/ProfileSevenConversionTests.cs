using FluentAssertions;
using Vora.Application.Streaming;
using Xunit;

namespace Vora.Application.Tests.Streaming;

public class ProfileSevenConversionTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Streaming", "Fixtures");

    private static byte[] Init => File.ReadAllBytes(Path.Combine(Fixtures, "profile7-init.mp4"));

    private static byte[] Segment => File.ReadAllBytes(Path.Combine(Fixtures, "profile7-segment.m4s"));

    private static List<byte[]> ReferenceNals => AnnexBNals(File.ReadAllBytes(Path.Combine(Fixtures, "profile7-segment-as-8.1.hevc")));

    [Fact]
    public void The_init_segment_names_the_HEVC_track_and_its_NAL_length_size()
    {
        FragmentedMp4Init.HevcTrackOf(Init).Should().Be(new HevcTrack(1, 4));
    }

    [Fact]
    public void Every_frame_of_a_profile_7_segment_carries_an_RPU_and_an_enhancement_layer()
    {
        var samples = FragmentedMp4Samples.TrackSamples(Segment, 1);

        samples.Should().NotBeNull();
        samples!.Should().HaveCount(12);
        samples.Should().OnlyContain(sample => Types(sample).Contains(DolbyVisionRpus.RpuNalType) && Types(sample).Contains(DolbyVisionRpus.EnhancementLayerNalType));
        ProfileSevenConversion.CarriedRpus(Init, Segment).Should().HaveCount(12);
    }

    [Fact]
    public void Writing_the_converted_RPUs_back_gives_the_frames_dovi_tool_convert_discard_writes()
    {
        var reference = ReferenceNals;
        var converted = reference.Where(nal => NalType(nal) == DolbyVisionRpus.RpuNalType).Select(nal => nal[2..]).ToList();

        var rewritten = ProfileSevenConversion.WithConvertedRpus(Init, Segment, converted);

        rewritten.Should().NotBeNull();
        var nals = FragmentedMp4Samples.TrackSamples(rewritten!, 1)!.SelectMany(sample => SampleNals(sample.ToArray())).ToList();
        nals.Should().HaveCount(reference.Count);
        for (int i = 0; i < nals.Count; i++) nals[i].Should().Equal(reference[i], $"NAL {i} matches dovi_tool");
    }

    [Fact]
    public void The_audio_samples_come_through_byte_for_byte()
    {
        var converted = ReferenceNals.Where(nal => NalType(nal) == DolbyVisionRpus.RpuNalType).Select(nal => nal[2..]).ToList();
        var before = FragmentedMp4Samples.TrackSamples(Segment, 2)!;

        var after = FragmentedMp4Samples.TrackSamples(ProfileSevenConversion.WithConvertedRpus(Init, Segment, converted)!, 2)!;

        before.Should().NotBeEmpty();
        after.Select(sample => sample.ToArray()).Should().BeEquivalentTo(before.Select(sample => sample.ToArray()), options => options.WithStrictOrdering());
    }

    [Fact]
    public void Too_few_converted_RPUs_leave_the_segment_alone()
    {
        ProfileSevenConversion.WithConvertedRpus(Init, Segment, [[0x19]]).Should().BeNull();
    }

    [Fact]
    public void Without_Dolby_Vision_the_frames_keep_everything_but_the_RPU_and_the_enhancement_layer()
    {
        var expected = ReferenceNals.Where(nal => NalType(nal) != DolbyVisionRpus.RpuNalType).ToList();

        var stripped = ProfileSevenConversion.WithoutDolbyVision(Init, Segment);

        var nals = FragmentedMp4Samples.TrackSamples(stripped!, 1)!.SelectMany(sample => SampleNals(sample.ToArray())).ToList();
        nals.Should().HaveCount(expected.Count);
        for (int i = 0; i < nals.Count; i++) nals[i].Should().Equal(expected[i]);
    }

    [Fact]
    public void A_profile_7_record_goes_out_as_profile_8_1_on_its_HDR10_base_layer()
    {
        var delivered = ProfileSevenConversion.Delivered(new DolbyVisionConfiguration(7, 6, 6, RpuPresent: true, EnhancementLayerPresent: true));

        delivered.Should().Be(new DolbyVisionConfiguration(8, 6, 1, RpuPresent: true, EnhancementLayerPresent: false));
        delivered.CodecString.Should().Be("dvh1.08.06");
        delivered.SampleEntry.Should().Be("hvc1");
        ProfileSevenConversion.Delivered(new DolbyVisionConfiguration(8, 6, 1)).Should().Be(new DolbyVisionConfiguration(8, 6, 1));
    }

    [Fact]
    public void An_RPU_file_reads_back_the_RPUs_written_into_it()
    {
        byte[][] rpus = [[0x19, 0x08, 0x00, 0x00, 0x03, 0x01, 0x80], [0x19, 0x01, 0x80]];

        DolbyVisionRpus.ReadRpuFile(DolbyVisionRpus.RpuFile(rpus)).Should().BeEquivalentTo(rpus, options => options.WithStrictOrdering());
    }

    private static int NalType(byte[] nal) => (nal[0] >> 1) & 0x3F;

    private static List<int> Types(ReadOnlyMemory<byte> sample) => [.. SampleNals(sample.ToArray()).Select(NalType)];

    private static List<byte[]> SampleNals(byte[] sample)
    {
        var nals = new List<byte[]>();
        for (int position = 0; position < sample.Length;)
        {
            int length = sample[position] << 24 | sample[position + 1] << 16 | sample[position + 2] << 8 | sample[position + 3];
            nals.Add(sample[(position + 4)..(position + 4 + length)]);
            position += 4 + length;
        }
        return nals;
    }

    private static List<byte[]> AnnexBNals(byte[] stream) => DolbyVisionRpus.ReadRpuFile(stream);
}
