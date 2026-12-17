namespace Vora.ServerSetup.Tests;

public class DatabaseSnapshotsTests
{
    private static readonly ServerLayout Layout = new(@"C:\Program Files\Vora", @"C:\ProgramData\Vora");

    [Fact]
    public void The_newest_copy_in_the_updates_folder_is_restored_by_default()
    {
        var folder = Path.Combine(Path.GetTempPath(), "vora-snapshots-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            DatabaseSnapshots.Newest(folder).Should().BeNull();

            var older = Path.Combine(folder, "vora-1.4.3-20261217-001129.dump");
            var newer = Path.Combine(folder, "vora-1.4.4-20261217-002049.dump");
            var other = Path.Combine(folder, "Vora-Server-Setup-1.4.4.exe");
            File.WriteAllText(older, "a");
            File.WriteAllText(newer, "b");
            File.WriteAllText(other, "c");
            File.SetLastWriteTimeUtc(older, new DateTime(2026, 12, 17, 0, 11, 29, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(newer, new DateTime(2026, 12, 17, 0, 20, 49, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(other, new DateTime(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc));

            DatabaseSnapshots.Newest(folder).Should().Be(newer);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_missing_updates_folder_has_no_copy()
    {
        DatabaseSnapshots.Newest(Path.Combine(Path.GetTempPath(), "vora-none-" + Guid.NewGuid().ToString("N"))).Should().BeNull();
    }

    [Fact]
    public void The_restore_recreates_the_database_from_the_maintenance_database_with_no_password_on_the_command_line()
    {
        var login = new DatabaseLogin(54329, "vora", "secret-password");

        var arguments = DatabaseSnapshots.RestoreArguments(login, @"C:\ProgramData\Vora\updates\vora-1.4.4-20261217-002049.dump");

        arguments.Should().Equal(
            "--clean", "--create", "--if-exists", "--exit-on-error",
            "--host=127.0.0.1", "--port=54329", "--username=vora", "--dbname=postgres", "--no-password",
            @"C:\ProgramData\Vora\updates\vora-1.4.4-20261217-002049.dump");
        arguments.Should().NotContain(argument => argument.Contains("secret-password"));
    }

    [Fact]
    public void Only_the_bundled_database_has_a_login_to_restore_with()
    {
        var bundled = ServerConfig.Prepare(null, Layout, null, () => 54329, count => new byte[count]).Json;
        var own = ServerConfig.Prepare(null, Layout, "Host=db;Port=5432;Database=vora;Username=me;Password=pw", () => 54329, count => new byte[count]).Json;

        ServerConfig.BundledLoginIn(bundled).Should().Be(new DatabaseLogin(54329, "vora", Convert.ToHexStringLower(new byte[32])));
        ServerConfig.BundledLoginIn(own).Should().BeNull();
        ServerConfig.BundledLoginIn(null).Should().BeNull();
    }

    [Fact]
    public void Restore_snapshot_takes_an_optional_file()
    {
        SetupOptions.Parse(["restore-snapshot"]).Should().Be(new SetupOptions("restore-snapshot", null, null, null, false, false, true));
        SetupOptions.Parse(["restore-snapshot", "--file", @"D:\copy.dump"])?.File.Should().Be(@"D:\copy.dump");
        SetupOptions.Parse(["restore-snapshot", "--file"]).Should().BeNull();
        SetupOptions.Parse(["restore-snapshot", "--no-start"])?.Start.Should().BeFalse();
    }
}
