using System.Globalization;

namespace Vora.Updater;

internal sealed class UpdaterLog(string? file, TimeProvider clock, TextWriter? console = null)
{
    public const string FileName = "updater.log";

    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines => _lines;

    public void Write(string message)
    {
        var line = $"{clock.GetUtcNow().ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture)} {message}";
        _lines.Add(line);
        console?.WriteLine(line);
        if (file is null) return;
        try
        {
            File.AppendAllText(file, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            console?.WriteLine($"Could not write to {file}: {ex.Message}");
        }
    }
}
