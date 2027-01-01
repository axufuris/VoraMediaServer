using Vora.Plugins.Dtos;

namespace Vora.Application.Dictionary;

public class DictionaryEntryVM
{
    public string Word { get; set; } = string.Empty;
    public string? Url { get; set; }
    public string CreditText { get; set; } = string.Empty;
    public string CreditUrl { get; set; } = string.Empty;
    public List<DictionaryMeaningVM> Meanings { get; set; } = [];

    public static DictionaryEntryVM From(DictionaryEntry entry, CatalogCredit credit) => new()
    {
        Word = entry.Word,
        Url = entry.Url,
        CreditText = credit.Text,
        CreditUrl = credit.Url,
        Meanings = entry.Meanings.Select(meaning => new DictionaryMeaningVM
        {
            Word = meaning.Word,
            Language = meaning.Language,
            PartOfSpeech = meaning.PartOfSpeech,
            Definitions = meaning.Definitions.Select(definition => new DictionaryDefinitionVM { Text = definition.Text, Example = definition.Example }).ToList(),
        }).ToList(),
    };
}

public class DictionaryMeaningVM
{
    public string Word { get; set; } = string.Empty;
    public string? Language { get; set; }
    public string? PartOfSpeech { get; set; }
    public List<DictionaryDefinitionVM> Definitions { get; set; } = [];
}

public class DictionaryDefinitionVM
{
    public string Text { get; set; } = string.Empty;
    public string? Example { get; set; }
}
