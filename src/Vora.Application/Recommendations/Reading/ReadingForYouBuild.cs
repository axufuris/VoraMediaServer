using Vora.Application.SmartLists;

namespace Vora.Application.Recommendations.Reading;

public sealed record ReadingForYouBuild(ReadingShelfKind Kind, bool IsAi)
{
    private const string Local = "reading:";
    private const string Ai = "reading-ai:";

    public string Id => (IsAi ? Ai : Local) + Kind;

    public static ReadingForYouBuild? Parse(string id)
    {
        var isAi = id.StartsWith(Ai, StringComparison.Ordinal);
        if (!isAi && !id.StartsWith(Local, StringComparison.Ordinal)) return null;
        return Enum.TryParse<ReadingShelfKind>(id[(isAi ? Ai : Local).Length..], out var kind) ? new ReadingForYouBuild(kind, isAi) : null;
    }
}
