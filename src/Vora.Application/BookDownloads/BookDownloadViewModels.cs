namespace Vora.Application.BookDownloads;

public class BookDownloadsVM
{
    public string Title { get; set; } = string.Empty;
    public List<BookDownloadFileVM> Files { get; set; } = [];
    public EReaderVM EReader { get; set; } = new();
}

public class BookDownloadFileVM
{
    public Guid Id { get; set; }
    public string Format { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool HasEpubCopy { get; set; }
    public bool CanSend { get; set; }
}

public class EReaderVM
{
    public bool IsEmailReady { get; set; }
    public string? Address { get; set; }
    public string? SentFrom { get; set; }
}

public class BookDownloadAddressVM
{
    public string Url { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}
