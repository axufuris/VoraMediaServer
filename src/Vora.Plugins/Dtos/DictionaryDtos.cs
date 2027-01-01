namespace Vora.Plugins.Dtos;

public sealed record DictionaryEntry(string Word, IReadOnlyList<DictionaryMeaning> Meanings, string? Url = null, bool IsWhole = true);

public sealed record DictionaryMeaning(string Word, string? Language, string? PartOfSpeech, IReadOnlyList<DictionaryDefinition> Definitions);

public sealed record DictionaryDefinition(string Text, string? Example = null);
