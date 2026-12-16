using Vora.Infrastructure.FileSystem;

namespace Vora.Infrastructure.Tests.FileSystem;

public class BrowsableDrivesTests
{
    [Fact]
    public void Ready_local_network_and_removable_drives_are_offered_in_letter_order()
    {
        var roots = BrowsableDrives.From(
        [
            new DriveFacts(@"E:\", DriveType.Removable, true, "USB"),
            new DriveFacts(@"C:\", DriveType.Fixed, true, "Windows"),
            new DriveFacts(@"Z:\", DriveType.Network, true, null),
            new DriveFacts(@"D:\", DriveType.Fixed, true, ""),
        ]);

        roots.Select(root => (root.Label, root.Path)).Should().Equal(
            ("Windows (C:)", @"C:\"),
            ("Local Disk (D:)", @"D:\"),
            ("USB (E:)", @"E:\"),
            ("Network Drive (Z:)", @"Z:\"));
    }

    [Fact]
    public void Optical_ram_and_drives_that_are_not_ready_are_left_out()
    {
        var roots = BrowsableDrives.From(
        [
            new DriveFacts(@"F:\", DriveType.CDRom, true, "DVD"),
            new DriveFacts(@"R:\", DriveType.Ram, true, "RAM"),
            new DriveFacts(@"G:\", DriveType.Removable, false, null),
            new DriveFacts(@"Y:\", DriveType.NoRootDirectory, true, null),
        ]);

        roots.Should().BeEmpty();
    }
}
