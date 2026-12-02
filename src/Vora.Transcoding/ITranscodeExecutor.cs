namespace Vora.Transcoding;

internal interface ITranscodeExecutor
{
    ITranscodeRun Prepare(TranscodeJob job);
}

internal interface ITranscodeRun : IDisposable
{
    IReadOnlyList<string> Arguments { get; }

    bool HasExited { get; }

    TranscodeExit? Exit { get; }

    void Start(TranscodeCallbacks callbacks);

    Task<bool> SetPausedAsync(bool paused);

    void Stop();
}
