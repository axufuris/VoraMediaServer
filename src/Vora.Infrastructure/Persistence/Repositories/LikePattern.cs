namespace Vora.Infrastructure.Persistence.Repositories;

public static class LikePattern
{
    public static string Containing(string text) => $"%{Escape(text)}%";

    public static string StartingWith(string text) => $"{Escape(text)}%";

    public static string Exactly(string text) => Escape(text);

    public static List<string> Words(string? text) =>
        (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Containing).ToList();

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
