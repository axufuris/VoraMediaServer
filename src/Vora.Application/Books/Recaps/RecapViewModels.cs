namespace Vora.Application.Books.Recaps;

public class RecapPersonVM
{
    public string Name { get; set; } = string.Empty;
    public string About { get; set; } = string.Empty;
}

public class BookRecapVM
{
    public bool IsAvailable { get; set; }
    public bool IsOn { get; set; }
    public bool IsSentToOpenAi { get; set; }
    public RecapState State { get; set; }
    public double Done { get; set; }
    public double ReadTo { get; set; }
    public bool HasReadOn { get; set; }
    public string? Problem { get; set; }
    public List<string> Recap { get; set; } = [];
    public List<RecapPersonVM> People { get; set; } = [];
}
