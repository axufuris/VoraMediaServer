using Vora.Application.Artwork;

namespace Vora.Application.Books.ViewModels;

public class CatalogCreditVM
{
    public string Text { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
}

public class BookMatchesVM
{
    public string Title { get; set; } = string.Empty;
    public string? Author { get; set; }
    public List<BookMatchVM> Matches { get; set; } = [];
    public List<string> Unavailable { get; set; } = [];
}

public class BookMatchVM
{
    public string ProviderId { get; set; } = string.Empty;
    public string ProviderName { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;
    public string? Region { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Subtitle { get; set; }
    public string? Authors { get; set; }
    public string? Narrators { get; set; }
    public int? Year { get; set; }
    public double? LengthSeconds { get; set; }

    [RemoteImage]
    public string? CoverUrl { get; set; }
}

public class BookPersonDetailsVM : BookPersonVM
{
    public string? Biography { get; set; }
    public List<string> OtherNames { get; set; } = [];
    public List<CatalogCreditVM> Credits { get; set; } = [];
}
