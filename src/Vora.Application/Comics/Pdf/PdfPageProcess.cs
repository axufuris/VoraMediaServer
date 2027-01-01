using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Vora.Application.Books.Files;

namespace Vora.Application.Comics.Pdf;

public sealed record PdfPageProcessOptions(string FileName, IReadOnlyList<string> Arguments)
{
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromSeconds(60);
    public long MemoryLimitBytes { get; init; } = 1024L * 1024 * 1024;
    public int MaxAtOnce { get; init; } = 2;
    public int MaxPages { get; init; } = ComicLimits.Default.MaxPages;
    public long MaxOutputBytes { get; init; } = 64L * 1024 * 1024;

    public static PdfPageProcessOptions ThisProgram()
    {
        var program = Environment.ProcessPath ?? throw new InvalidOperationException("This program's own path isn't known.");
        var startedByDotnet = Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        return new PdfPageProcessOptions(program, startedByDotnet && Assembly.GetEntryAssembly() is { } entry ? [entry.Location] : []);
    }
}

public sealed record PdfContentsEntry(string Title, int Page, int Depth);

public sealed record PdfFacts(string? Title, string? Author, int PageCount, IReadOnlyList<PdfContentsEntry> Contents);

public interface IPdfPages
{
    Task<PdfFacts> GetFactsAsync(string path, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<(double Width, double Height)>> GetSizesAsync(string path, CancellationToken cancellationToken = default);
    Task<byte[]> DrawAsync(string path, int index, int width, CancellationToken cancellationToken = default);
}

public sealed class PdfPageProcess(PdfPageProcessOptions options) : IPdfPages
{
    private static readonly TimeSpan MemoryCheckEvery = TimeSpan.FromMilliseconds(100);
    private static readonly string[] KeptVariables = ["PATH", "SystemRoot", "windir", "TEMP", "TMP", "TMPDIR", "HOME", "LD_LIBRARY_PATH", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64", "DOTNET_ROLL_FORWARD", "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"];

    private readonly SemaphoreSlim _turns = new(options.MaxAtOnce);

    public async Task<IReadOnlyList<(double Width, double Height)>> GetSizesAsync(string path, CancellationToken cancellationToken = default)
    {
        var output = await RunAsync([PdfPageHost.SizesCommand, path, options.MaxPages.ToString(CultureInfo.InvariantCulture)], cancellationToken);
        return Encoding.UTF8.GetString(output)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' '))
            .Select(sides => (Side(sides[0]), Side(sides[1])))
            .ToList();
    }

    public async Task<PdfFacts> GetFactsAsync(string path, CancellationToken cancellationToken = default) =>
        JsonSerializer.Deserialize<PdfFacts>(await RunAsync([PdfPageHost.FactsCommand, path], cancellationToken))
            ?? throw new BookFileException(BookFileProblem.Damaged, "The PDF is damaged and can't be read.");

    public Task<byte[]> DrawAsync(string path, int index, int width, CancellationToken cancellationToken = default) =>
        RunAsync([PdfPageHost.DrawCommand, path, index.ToString(CultureInfo.InvariantCulture), width.ToString(CultureInfo.InvariantCulture)], cancellationToken);

    private static double Side(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    private async Task<byte[]> RunAsync(string[] arguments, CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken);
        try
        {
            using var process = new Process { StartInfo = StartInfo(arguments) };
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            try
            {
                process.Start();
            }
            catch (Win32Exception ex)
            {
                throw new BookFileException(BookFileProblem.Unsupported, "Vora can't draw PDF pages on this system.", ex);
            }
            stop.CancelAfter(options.TimeLimit);
            var memory = WatchMemoryAsync(process, stop);
            try
            {
                var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, stop.Token);
                var output = await ReadOutputAsync(process.StandardOutput.BaseStream, stop.Token);
                await errors;
                await process.WaitForExitAsync(stop.Token);
                return process.ExitCode switch
                {
                    PdfPageHost.Done when output.Length > 0 => output,
                    PdfPageHost.Protected => throw new BookFileException(BookFileProblem.Protected, "The PDF needs a password."),
                    PdfPageHost.TooLarge => throw new BookFileException(BookFileProblem.TooLarge, "The PDF holds more than Vora allows."),
                    PdfPageHost.NoLibrary => throw new BookFileException(BookFileProblem.Unsupported, "Vora can't draw PDF pages on this system."),
                    _ => throw new BookFileException(BookFileProblem.Damaged, "The PDF is damaged and can't be read.")
                };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new BookFileException(BookFileProblem.TooLarge, "The PDF took more time or memory to read than Vora allows.");
            }
            finally
            {
                Kill(process);
                await stop.CancelAsync();
                await memory;
            }
        }
        finally
        {
            _turns.Release();
        }
    }

    private ProcessStartInfo StartInfo(string[] arguments)
    {
        var start = new ProcessStartInfo(options.FileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in options.Arguments.Append(PdfPageHost.Switch).Concat(arguments)) start.ArgumentList.Add(argument);

        var kept = KeptVariables.Where(start.Environment.ContainsKey).ToDictionary(name => name, name => start.Environment[name]);
        start.Environment.Clear();
        foreach (var (name, value) in kept) start.Environment[name] = value;
        start.Environment["DOTNET_gcServer"] = "0";
        start.Environment["DOTNET_EnableDiagnostics"] = "0";
        return start;
    }

    private async Task<byte[]> ReadOutputAsync(Stream source, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (output.Length + read > options.MaxOutputBytes) throw new BookFileException(BookFileProblem.TooLarge, "The PDF page is larger than Vora allows.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private async Task WatchMemoryAsync(Process process, CancellationTokenSource stop)
    {
        try
        {
            while (!process.HasExited)
            {
                await Task.Delay(MemoryCheckEvery, stop.Token);
                process.Refresh();
                if (!process.HasExited && process.WorkingSet64 > options.MemoryLimitBytes) await stop.CancelAsync();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException)
        {
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
        }
    }
}
