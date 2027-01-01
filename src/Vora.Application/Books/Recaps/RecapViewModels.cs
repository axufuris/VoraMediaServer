namespace Vora.Application.Books.Recaps;

public class RecapPersonVM
{
    public string Name { get; set; } = string.Empty;
    public string About { get; set; } = string.Empty;
}

public class WrittenFromBookVM
{
    public bool IsAvailable { get; set; }
    public bool IsOn { get; set; }
    public bool IsSentToOpenAi { get; set; }
    public RecapState State { get; set; }
    public double Done { get; set; }
    public double ReadTo { get; set; }
    public bool HasReadOn { get; set; }
    public string? Problem { get; set; }
}

public class BookRecapVM : WrittenFromBookVM
{
    public List<string> Recap { get; set; } = [];
    public List<RecapPersonVM> People { get; set; } = [];
}

public class BookCharacterVM
{
    public string Name { get; set; } = string.Empty;
    public List<string> AlsoCalled { get; set; } = [];
    public string About { get; set; } = string.Empty;
    public string? FirstSeen { get; set; }
}

public class BookCharactersVM : WrittenFromBookVM
{
    public List<BookCharacterVM> Characters { get; set; } = [];
}
