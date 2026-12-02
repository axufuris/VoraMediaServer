namespace Vora.Application.Workers;

public class WorkersOptions
{
    public const string SectionName = "Workers";

    public bool Enabled { get; set; }

    public string JoinToken { get; set; } = string.Empty;

    public bool Dispatch { get; set; }

    public bool AcceptsWorkers => Enabled && !string.IsNullOrWhiteSpace(JoinToken);
}
