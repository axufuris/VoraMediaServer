using Vora.Transcoding.Hosting.Setup;

namespace Vora.ServerSetup.Tests;

public class ServerPlanTests
{
    private static readonly ServerLayout Layout = new(@"C:\Program Files\Vora", @"C:\ProgramData\Vora");

    [Fact]
    public void The_database_service_runs_pg_ctl_under_its_own_virtual_account()
    {
        var create = ServerPlan.Database(Layout, exists: false);

        create[0].Arguments.Should().Equal(
            "create", "VoraPostgres",
            "binPath=", @"""C:\Program Files\Vora\postgres\bin\pg_ctl.exe"" runservice -N VoraPostgres -D ""C:\ProgramData\Vora\postgres-data"" -w",
            "start=", "auto", "obj=", @"NT SERVICE\VoraPostgres", "DisplayName=", "Vora Database");
        create.Select(command => command.Arguments[0]).Should().Equal("create", "description", "failure", "failureflag", "sidtype");
        ServerPlan.Database(Layout, exists: true)[0].Arguments[0].Should().Be("config");
    }

    [Fact]
    public void The_server_service_waits_for_its_database_and_keeps_its_account_on_an_upgrade()
    {
        var create = ServerPlan.Server(Layout, exists: false, bundledDatabase: true);
        var upgrade = ServerPlan.Server(Layout, exists: true, bundledDatabase: true);

        create[0].Arguments.Should().Equal(
            "create", "Vora", "binPath=", @"""C:\Program Files\Vora\Vora.Api.exe""", "start=", "delayed-auto",
            "depend=", "VoraPostgres", "obj=", @"NT SERVICE\Vora", "DisplayName=", "Vora Media Server");
        upgrade[0].Arguments.Should().NotContain("obj=");
        ServerPlan.Server(Layout, exists: true, bundledDatabase: false)[0].Arguments.Should().ContainInOrder("depend=", "/");
        create[2].Arguments.Should().Equal("failure", "Vora", "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000");
    }

    [Fact]
    public void The_update_service_runs_the_updater_as_local_system_and_only_the_server_may_start_it()
    {
        var create = ServerPlan.Updater(Layout, exists: false);

        create[0].Arguments.Should().Equal(
            "create", "VoraUpdate",
            "binPath=", @"""C:\Program Files\Vora\updater\Vora.Updater.exe"" --product server --updates ""C:\ProgramData\Vora\updates"" --service",
            "start=", "demand", "obj=", "LocalSystem", "DisplayName=", "Vora Update");
        ServerPlan.Updater(Layout, exists: true)[0].Arguments[0].Should().Be("config");
        create[2].Arguments.Should().Equal("sdset", "VoraUpdate", ServiceSecurity.StartableBy(ServiceSecurity.ServiceSid("Vora")));
    }

    [Fact]
    public void The_service_environment_carries_the_port_the_temp_folder_and_the_config_file()
    {
        ServerPlan.Environment(Layout, 8096).Should().Equal(
            "ASPNETCORE_HTTP_PORTS=8096",
            @"TEMP=C:\ProgramData\Vora\temp",
            @"TMP=C:\ProgramData\Vora\temp",
            @"Vora__ConfigFile=C:\ProgramData\Vora\config\appsettings.json");

        var command = ServerPlan.SetEnvironment(Layout, 8096);
        command.Tool.Should().Be("reg.exe");
        command.Arguments.Should().ContainInOrder(@"HKLM\SYSTEM\CurrentControlSet\Services\Vora", "/v", "Environment", "/t", "REG_MULTI_SZ", "/d");
        command.Arguments.Should().Contain(@"ASPNETCORE_HTTP_PORTS=8096\0TEMP=C:\ProgramData\Vora\temp\0TMP=C:\ProgramData\Vora\temp\0Vora__ConfigFile=C:\ProgramData\Vora\config\appsettings.json");
    }

    [Fact]
    public void The_server_reads_its_config_writes_its_data_and_never_touches_the_database_files()
    {
        var server = ServiceSecurity.ServiceSid("Vora");
        var database = ServiceSecurity.ServiceSid("VoraPostgres");
        var folders = ServerPlan.Folders(Layout, null, bundledDatabase: true);

        folders[0].Arguments.Should().Equal(@"C:\ProgramData\Vora", "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", "/Q");
        folders[1].Arguments.Should().Equal(@"C:\ProgramData\Vora\config", "/grant", $"*{server}:(OI)(CI)RX", "/Q");
        folders.Where(command => command.Arguments.Contains($"*{server}:(OI)(CI)M")).Select(command => command.Arguments[0]).Should().Equal(
            @"C:\ProgramData\Vora\data", @"C:\ProgramData\Vora\transcode", @"C:\ProgramData\Vora\temp", @"C:\ProgramData\Vora\updates");
        folders.Should().ContainSingle(command => command.Arguments[0] == @"C:\ProgramData\Vora\postgres-data")
            .Which.Arguments.Should().Equal(@"C:\ProgramData\Vora\postgres-data", "/grant", $"*{database}:(OI)(CI)F", "/Q");
        folders.SelectMany(command => command.Arguments).Should().NotContain(argument => argument.Contains(server) && argument.Contains("postgres"));
    }

    [Fact]
    public void A_user_account_gets_the_same_rights_as_the_service()
    {
        var folders = ServerPlan.Folders(Layout, "S-1-5-21-1-2-3-1001", bundledDatabase: false);

        folders[1].Arguments.Should().Contain("*S-1-5-21-1-2-3-1001:(OI)(CI)RX");
        folders[2].Arguments.Should().Contain("*S-1-5-21-1-2-3-1001:(OI)(CI)M");
        folders.Should().NotContain(command => command.Arguments[0].EndsWith("postgres-data", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "profile=private,domain")]
    [InlineData(true, "profile=private,domain,public")]
    public void The_firewall_opens_the_web_port_and_lan_discovery_to_the_server_only(bool publicNetworks, string profile)
    {
        var rules = ServerPlan.Firewall(Layout, 8096, publicNetworks);

        rules.Take(2).Should().OnlyContain(command => command.Arguments[2] == "delete" && command.AcceptedExitCodes.Contains(1));
        rules[2].Arguments.Should().Contain(["name=Vora (HTTP)", "protocol=TCP", "localport=8096", @"program=C:\Program Files\Vora\Vora.Api.exe", profile]);
        rules[3].Arguments.Should().Contain(["name=Vora (LAN discovery)", "protocol=UDP", "localport=7360", profile]);
    }

    [Fact]
    public void Uninstalling_stops_the_server_before_its_database_and_deletes_all_three_even_when_they_are_gone()
    {
        var remove = ServerPlan.Remove();

        ServerPlan.StopOrder.Should().Equal("Vora", "VoraPostgres");
        remove.Take(3).Select(command => string.Join(' ', command.Arguments)).Should().Equal("delete Vora", "delete VoraPostgres", "delete VoraUpdate");
        remove.Take(3).Should().OnlyContain(command => command.AcceptedExitCodes.Contains(1060));
        remove.Should().Contain(command => command.Tool == "netsh.exe" && command.Arguments.Contains("name=Vora (HTTP)"));
    }

    [Fact]
    public void A_new_database_listens_on_this_pc_only_with_room_for_the_servers_connections()
    {
        var settings = BundledDatabaseSettings.Settings(54330);

        settings.Should().Contain("listen_addresses = '127.0.0.1,::1'").And.Contain("port = 54330").And.Contain("max_connections = 200");
        BundledDatabaseSettings.InitDbArguments(Layout, "vora", @"C:\t\pw.txt").Should().Equal(
            @"--pgdata=C:\ProgramData\Vora\postgres-data", "--username=vora", @"--pwfile=C:\t\pw.txt",
            "--auth=scram-sha-256", "--encoding=UTF8", "--locale=en-US", "--no-instructions");
    }

    [Fact]
    public void Install_options_are_read_from_the_command_line()
    {
        string[] args = ["install", "--app", @"C:V", "--http-port", "8096", "--account", "nas", "--keep-account", "--public", "--no-start"];

        SetupOptions.Parse(args).Should().Be(new SetupOptions("install", @"C:V", 8096, "nas", KeepAccount: true, PublicNetworks: true, Start: false));
        SetupOptions.Parse(["uninstall"]).Should().Be(new SetupOptions("uninstall", null, null, null, false, false, true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("install --http-port 0")]
    [InlineData("install --http-port 70000")]
    [InlineData("install --token x")]
    public void Bad_options_are_refused(string line)
    {
        SetupOptions.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Should().BeNull();
    }
}
