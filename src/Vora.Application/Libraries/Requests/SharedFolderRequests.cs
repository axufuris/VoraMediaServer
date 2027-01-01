using Vora.Domain.Enums;

namespace Vora.Application.Libraries.Requests;

public class FindSharedFoldersRequest
{
    public LibraryType Type { get; set; }
    public List<string> FolderPaths { get; set; } = new();
    public List<string>? ExcludeFilters { get; set; }
    public Guid? LibraryId { get; set; }
}

public class LeaveOutFolderRequest
{
    public string FolderPath { get; set; } = string.Empty;
}
