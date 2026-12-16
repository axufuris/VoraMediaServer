using System.ServiceProcess;
using Vora.Updater;

var commandLine = UpdaterCommandLine.Parse(args);
if (commandLine.Options is not { } options)
{
    await Console.Error.WriteLineAsync(commandLine.Error);
    await Console.Error.WriteLineAsync(UpdaterCommandLine.Usage);
    return 2;
}

Task<int> RunAsync(CancellationToken cancellationToken)
{
    var clock = TimeProvider.System;
    var log = new UpdaterLog(Path.Combine(options.WorkRoot, UpdaterLog.FileName), clock, commandLine.AsService ? null : Console.Out);
    try
    {
        SecureFolder.Create(options.WorkRoot, options.SecureWorkFolders);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        log.Write($"Refused: could not prepare {options.WorkRoot}: {ex.Message}");
        return Task.FromResult(UpdateRun.Refused);
    }
    return new UpdateRun(options, new ProcessInstallerLauncher(), log, clock).RunAsync(cancellationToken);
}

if (commandLine.AsService && OperatingSystem.IsWindows())
{
    using var service = new UpdaterService(options.ServiceName, RunAsync);
    ServiceBase.Run(service);
    return service.ExitCode;
}

return await RunAsync(CancellationToken.None);
