namespace Vora.Transcoding.Workers;

public sealed record SpeechModelFile(string FileName, long SizeBytes, string Sha256, string TimingPreset);

public sealed record StartListening(Guid JobId, SpeechModelFile Model, string? Language, double LengthSeconds, string Token)
{
    public override string ToString() => $"StartListening {{ JobId = {JobId}, Model = {Model.FileName}, Language = {Language}, LengthSeconds = {LengthSeconds} }}";
}

public sealed record ListeningFailed(Guid JobId, string Reason);
