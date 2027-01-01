namespace Vora.Application.Books.Import;

public class ReadingImportVM
{
    public ReadingExportSource? Source { get; set; }
    public string? ServerName { get; set; }
    public bool IsSaved { get; set; }

    public int Books { get; set; }
    public int Comics { get; set; }
    public int InLibrary { get; set; }
    public int NotInLibrary { get; set; }

    public int NewlyRead { get; set; }
    public int AlreadyRead { get; set; }
    public int DatesAdded { get; set; }
    public int Started { get; set; }
    public int PlacesAdded { get; set; }
    public int RatingsAdded { get; set; }
    public int RatingsKept { get; set; }
    public int WantToRead { get; set; }
    public int WantToReadAdded { get; set; }

    public List<ReadingImportTitleVM> Missing { get; set; } = [];
}

public class ReadingServerVM
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string WhereToFindTheKey { get; set; }
}

public class ReadingImportTitleVM
{
    public required string Title { get; set; }
    public string? Author { get; set; }
    public ExportedShelf Shelf { get; set; }
}
