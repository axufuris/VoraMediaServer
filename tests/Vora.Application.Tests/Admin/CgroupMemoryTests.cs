using Vora.Application.Admin;

namespace Vora.Application.Tests.Admin;

public sealed class CgroupMemoryTests
{
    [Fact]
    public void Leaves_out_inactive_file_cache_as_docker_stats_does()
    {
        var stat = "anon 400000000\nfile 900000000\nactive_file 100000000\ninactive_file 700000000\n";

        CgroupMemory.InUse("1300000000\n", stat, v2: true).Should().Be(600_000_000);
    }

    [Fact]
    public void Reads_cgroup_v1_by_its_total_inactive_file_line()
    {
        var stat = "cache 500\ninactive_file 999\ntotal_inactive_file 200\n";

        CgroupMemory.InUse("1000", stat, v2: false).Should().Be(800);
    }

    [Fact]
    public void Keeps_the_whole_usage_when_the_stat_file_is_missing_or_odd()
    {
        CgroupMemory.InUse("1000", null, v2: true).Should().Be(1000);
        CgroupMemory.InUse("1000", "inactive_file lots", v2: true).Should().Be(1000);
        CgroupMemory.InUse("1000", "inactive_file 5000", v2: true).Should().Be(1000);
    }

    [Fact]
    public void Has_no_reading_without_a_usage_number()
    {
        CgroupMemory.InUse(null, null, v2: true).Should().BeNull();
        CgroupMemory.InUse("max", null, v2: true).Should().BeNull();
        CgroupMemory.InUse("0", null, v2: true).Should().BeNull();
    }

    [Fact]
    public void The_server_reading_is_never_empty()
    {
        var reading = ServerMemory.Read();

        reading.Bytes.Should().BePositive();
        ServerMemory.Total().Should().BeGreaterThan(reading.Bytes);
    }
}
